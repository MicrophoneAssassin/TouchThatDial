using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Media.Control;
using static TouchThatDial.NativeMethods;

namespace TouchThatDial;

/// <summary>What a seek did: the player, the direction, the jump in seconds (0 = unknown), and, when the
/// player reports it, where the track now is and how long it is.</summary>
internal readonly record struct ScrubResult(string App, bool Forward, int Seconds, TimeSpan? Position = null,
    TimeSpan? Duration = null);

/// <summary>
/// Seeks the current player. VLC in the foreground gets keystrokes: Shift+Left/Right (short) and
/// Alt+Left/Right (medium). Anything else goes through the Windows media session (the same one the volume
/// flyout shows); a foreground browser (YouTube) only through its own session. If no session can seek,
/// browsers get J/L (10 s), Spotify gets Shift+Left/Right and other foreground apps plain Left/Right.
/// Browsers never get Left/Right: YouTube changes the volume with those while its volume slider has focus.
/// </summary>
internal static class MediaScrub
{
    private const ushort VK_LEFT = 0x25, VK_RIGHT = 0x27, VK_J = 0x4A, VK_L = 0x4C;

    /// <summary>Browser process names and how the HUD shows them.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Browsers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave",
        ["opera"] = "Opera", ["opera_gx"] = "Opera GX", ["vivaldi"] = "Vivaldi", ["arc"] = "Arc",
    };

    private static long _lastTick;

    /// <summary>Seeks in the foreground player. Returns what happened, for the HUD.</summary>
    public static ScrubResult Seek(bool forward)
    {
        string proc = ForegroundProcessName();
        long now = Environment.TickCount64;
        bool fast = now - _lastTick < 150; // quick turning escalates to the bigger jump
        _lastTick = now;

        ushort arrow = forward ? VK_RIGHT : VK_LEFT;
        if (string.Equals(proc, "vlc", StringComparison.OrdinalIgnoreCase))
        {
            Send(arrow, fast ? (ushort)VK_MENU : (ushort)VK_SHIFT); // Alt = medium (10 s), Shift = short (3 s)
            return new ScrubResult("VLC", forward, fast ? 10 : 3);
        }
        if (Browsers.TryGetValue(proc, out string? browser))
        {
            if (SessionSeek(forward, fast, proc) is { } sought) return sought;
            Send(forward ? VK_L : VK_J);
            return new ScrubResult(browser, forward, 10);
        }

        bool spotify = IsSpotify(proc);
        if (SessionSeek(forward, fast, proc) is { } seeked) return seeked;

        if (spotify)
        {
            Send(arrow, (ushort)VK_SHIFT); // Spotify's own seek shortcut
            return new ScrubResult("Spotify", forward, 0);
        }
        Send(arrow);
        return new ScrubResult("", forward, 0);
    }

    private static bool IsSpotify(string procOrAumid) => procOrAumid.Contains("spotify", StringComparison.OrdinalIgnoreCase);

    // ---- Windows media session (GlobalSystemMediaTransportControls) ----

    private static GlobalSystemMediaTransportControlsSessionManager? _manager;
    private static Task? _seek;
    private static long _seekStarted;
    private static string? _targetSession;   // session we last seeked
    private static TimeSpan _targetPosition;  // where we sent it; the player's reported position lags behind
    private static long _targetTick;
    private static DateTimeOffset _targetTime;
    private static long _lastNoSessionLog = -10_000;
    private static TimeSpan _targetEnd;        // track length when we seeked: a change means a new track

    /// <summary>
    /// Seeks a media session that supports it (see PickSession). Returns what it did, or null if no session could seek. Runs on the thread pool and
    /// waits briefly, so a player that hangs holds up the UI thread once, not on every detent.
    /// </summary>
    private static ScrubResult? SessionSeek(bool forward, bool fast, string proc)
    {
        // One at a time: they share the target below. A seek that never finishes is given up on after a while.
        if (_seek is { IsCompleted: false } && Environment.TickCount64 - _seekStarted < 5000)
            return new ScrubResult("", forward, 0);
        try
        {
            var task = Task.Run(() => SessionSeekAsync(forward, fast, proc));
            _seek = task;
            _seekStarted = Environment.TickCount64;
            // A late result may still seek, so don't also fall back to keystrokes on timeout.
            if (task.Wait(1000)) return task.Result;
            Log.Write("Media session seek timed out");
            return new ScrubResult("", forward, 0);
        }
        catch (Exception ex)
        {
            Log.Write("Media session seek failed", ex);
            _manager = null; // it stops working if Windows' media service restarts; the next seek asks for a new one
            return null;
        }
    }

    private static async Task<ScrubResult?> SessionSeekAsync(bool forward, bool fast, string proc)
    {
        var manager = _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var session = PickSession(manager, proc);
        if (session is null)
        {
            if (Environment.TickCount64 - _lastNoSessionLog > 5000)
            {
                _lastNoSessionLog = Environment.TickCount64;
                var all = manager.GetSessions().Select(s =>
                {
                    var info = s.GetPlaybackInfo();
                    return $"{s.SourceAppUserModelId} ({info.PlaybackStatus}, seekable {info.Controls.IsPlaybackPositionEnabled})";
                });
                Log.Write($"No seekable media session. Sessions: {string.Join("; ", all)}");
            }
            return null;
        }

        var timeline = session.GetTimelineProperties();
        var playback = session.GetPlaybackInfo();
        long now = Environment.TickCount64;
        var end = timeline.EndTime > timeline.StartTime ? timeline.EndTime : TimeSpan.MaxValue;

        // Where the player is now. Spotify only reports every few seconds, so extrapolate while playing.
        // Browsers may report only on play, pause and seek, so their last report can be much older.
        var maxAge = Browsers.ContainsKey(proc) ? TimeSpan.FromHours(12) : TimeSpan.FromMinutes(1);
        TimeSpan current = timeline.Position;
        if (playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            var elapsed = DateTimeOffset.Now - timeline.LastUpdatedTime;
            if (elapsed > TimeSpan.Zero && elapsed < maxAge)
                current += elapsed * (playback.PlaybackRate is double rate and > 0 ? rate : 1);
        }

        // Quick turns stack on our own last target, because the player's report lags behind the seek. Only
        // while it's the same session and track, and the player hasn't reported anything newer since the seek
        // (a newer report, e.g. after a track change, wins).
        bool sameTrack = _targetSession == session.SourceAppUserModelId && _targetEnd == timeline.EndTime;
        bool reportedSince = timeline.LastUpdatedTime > _targetTime;
        if (sameTrack && !reportedSince && now - _targetTick < 1500 && _targetPosition <= end)
            current = _targetPosition;
        if (current > end) current = end;

        int seconds = fast ? 10 : 5;
        var target = current + TimeSpan.FromSeconds(forward ? seconds : -seconds);
        if (target < timeline.StartTime) target = timeline.StartTime;
        if (target > end) target = end - TimeSpan.FromSeconds(1);

        if (!await session.TryChangePlaybackPositionAsync(target.Ticks))
        {
            Log.Write($"Media session seek refused: {session.SourceAppUserModelId} to {target} " +
                      $"(pos {timeline.Position}, end {timeline.EndTime}, {playback.PlaybackStatus})");
            _targetSession = null;
            return null;
        }

        _targetSession = session.SourceAppUserModelId;
        _targetEnd = timeline.EndTime;
        _targetPosition = target;
        _targetTick = now;
        _targetTime = DateTimeOffset.Now;
        TimeSpan? length = end == TimeSpan.MaxValue ? null : end - timeline.StartTime;
        string app = Browsers.GetValueOrDefault(proc) ?? SessionName(session.SourceAppUserModelId);
        return new ScrubResult(app, forward, seconds,
            target - timeline.StartTime, length);
    }

    /// <summary>
    /// A foreground browser gets only its own session (playing first), so scrubbing YouTube can't move Spotify.
    /// Otherwise: Spotify if it's in the foreground, then the current session, then any playing one.
    /// </summary>
    private static GlobalSystemMediaTransportControlsSession? PickSession(
        GlobalSystemMediaTransportControlsSessionManager manager, string proc)
    {
        static bool CanSeek(GlobalSystemMediaTransportControlsSession s)
        {
            try { return s.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled; }
            catch (Exception) { return false; }
        }

        var sessions = manager.GetSessions();
        if (Browsers.ContainsKey(proc))
        {
            // Without a known length the reported position can't be trusted either, so leave those to keystrokes.
            return sessions
                .Where(s => IsBrowserSession(s.SourceAppUserModelId, proc) && CanSeek(s)
                            && s.GetTimelineProperties() is { } t && t.EndTime > t.StartTime)
                .OrderByDescending(s => s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                .FirstOrDefault();
        }
        if (IsSpotify(proc) && sessions.FirstOrDefault(s => IsSpotify(s.SourceAppUserModelId) && CanSeek(s)) is { } spotify)
            return spotify;
        var current = manager.GetCurrentSession();
        if (current is not null && CanSeek(current)) return current;
        return sessions.FirstOrDefault(s => CanSeek(s) &&
            s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
    }

    /// <summary>Whether a session belongs to the browser, e.g. "Chrome", "Chrome._crx_…" (installed app) or "MSEdge".</summary>
    private static bool IsBrowserSession(string aumid, string proc) =>
        aumid.Contains(proc.Equals("opera_gx", StringComparison.OrdinalIgnoreCase) ? "opera" : proc, StringComparison.OrdinalIgnoreCase)
        // Firefox identifies itself by a hash of its install folder; this is the default one.
        || (proc.Equals("firefox", StringComparison.OrdinalIgnoreCase) && aumid.Contains("308046B0AF4A39CB", StringComparison.OrdinalIgnoreCase));

    private static string SessionName(string aumid)
    {
        if (IsSpotify(aumid)) return "Spotify";
        string name = aumid;
        int bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Length > 20 ? name[..20] : name;
    }

    internal static string ForegroundProcessName()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "";
            GetWindowThreadProcessId(hwnd, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception) { return ""; }
    }

    private static void Send(ushort vk, ushort modifier = 0)
    {
        var inputs = new List<INPUT>();
        if (modifier != 0) inputs.Add(Key(modifier, up: false));
        inputs.Add(Key(vk, up: false));
        inputs.Add(Key(vk, up: true));
        if (modifier != 0) inputs.Add(Key(modifier, up: true));
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Types one character into the foreground window. Sent as the character itself rather than a key, so it arrives
    /// the same on every keyboard layout and whether or not Shift is held.
    /// </summary>
    internal static void SendChar(char c)
    {
        var inputs = new[] { Char(c, up: false), Char(c, up: true) };
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) != inputs.Length)
            Log.Write($"Typing '{c}' failed (error {Marshal.GetLastWin32Error()})");
    }

    private static INPUT Char(char c, bool up) => new()
    {
        type = 1,
        U = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = 4u | (up ? 2u : 0) } }, // 4 = KEYEVENTF_UNICODE
    };

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = 1,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = (uint)(up ? 2 : 0) | (IsExtended(vk) ? 1u : 0u) } },
    };

    private static bool IsExtended(ushort vk) => vk is VK_LEFT or VK_RIGHT;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi; // sizes the union correctly on x64
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
}
