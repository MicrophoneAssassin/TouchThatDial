using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace TouchThatDial;

/// <summary>Result of an App Volume turn. Level is -1 when the app has no audio session.</summary>
internal readonly record struct AppVolumeResult(string App, int Level);

internal enum Bucket
{
    None,
    Game,
    Chat,
}

/// <summary>
/// Applies the ChatMix blend to per-application WASAPI sessions (the same sliders you see in the
/// Windows Volume Mixer). All calls are made from the UI thread.
/// </summary>
internal sealed class AudioMixer : IDisposable
{
    private sealed record TrackedSession(AudioSessionControl Control, string Id, string ProcessName, int ProcessId, bool IsSystemSounds, bool IsDiscordSounds);

    // Session instance identifiers look like "...|\Device\HarddiskVolume3\...\Discord.exe%b{...}|1%b1234".
    private static readonly Regex ExeFromIdentifier = new(@"\\([^\\|%]+?)\.exe%", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly List<SessionList> _devices = new();
    private readonly HashSet<string> _touched = new(StringComparer.Ordinal); // sessions whose volume we set
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);   // sessions already given the blend
    // Levels set with the dial (App Volume, Spotify / YouTube), by process name. The blend is applied on top.
    private readonly Dictionary<string, float> _appLevels = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _ownPid = Environment.ProcessId;
    private List<TrackedSession> _sessions = new();
    private string _deviceSignature = "";
    private long _lastRefresh;
    private AppConfig _config;
    private bool _softenDiscord; // Discord isn't the app in front, and its sounds should be softer then

    public AudioMixer(AppConfig config, int initialBalance)
    {
        _config = config;
        Balance = ChatMix.Clamp(initialBalance);
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(_deviceWatcher);
            RebuildDevicesIfChanged(force: true);
            WatchMasterDevice();
            RefreshSessions();
            _softenDiscord = ShouldSoftenDiscord();
            ApplyAll();
        }
        catch (Exception ex)
        {
            // The audio service may not be up yet right after signing in. The next poll tries again.
            Log.Write("Audio isn't ready yet", ex);
            CheckDevices();
        }
    }

    /// <summary>
    /// Errors Windows gives while a device or app comes or goes. NAudio turns some of them into .NET exceptions
    /// of other types.
    /// </summary>
    private static bool IsAudioFailure(Exception ex) => ex is COMException or InvalidCastException or ArgumentException
        or InvalidComObjectException or UnauthorizedAccessException or FileNotFoundException;

    public int Balance { get; private set; }

    public void UpdateConfig(AppConfig config)
    {
        // ApplyAll() puts sessions that left a bucket back to 100%, so no restore pass (and no audible blip) is needed.
        _config = config;
        RebuildDevicesIfChanged(force: false);
        RefreshSessions();
        _softenDiscord = ShouldSoftenDiscord();
        ApplyAll();
    }

    public void SetBalance(int balance)
    {
        Balance = ChatMix.Clamp(balance);
        if (Environment.TickCount64 - _lastRefresh > 1000) RefreshSessions();
        ApplyAll();
    }

    /// <summary>Periodic tick: follow default-device changes and give newly launched apps the current blend.</summary>
    public void Poll()
    {
        // Windows reports device changes, so this is only a safety net in case it stops (e.g. its audio service restarted).
        if (Environment.TickCount64 - _lastDeviceCheck > DeviceCheckMs) CheckDevices();
        RebuildDevicesIfChanged(force: false);
        WatchMasterDevice();
        RefreshSessions();
        foreach (var session in _sessions)
        {
            if (_known.Add(session.Id)) Apply(session);
        }
        FollowForeground();
    }

    private const int DeviceCheckMs = 300_000;
    private long _lastDeviceCheck = Environment.TickCount64;

    /// <summary>Looks at the devices again on the next poll, without waiting for Windows to report a change.</summary>
    public void CheckDevices()
    {
        _lastDeviceCheck = Environment.TickCount64;
        _deviceWatcher.MarkChanged();
    }

    /// <summary>Makes Discord's message sounds softer or puts them back, depending on whether Discord is in front.</summary>
    public void FollowForeground()
    {
        bool soften = ShouldSoftenDiscord();
        if (soften == _softenDiscord) return;
        _softenDiscord = soften;
        foreach (var session in _sessions)
        {
            if (session.IsDiscordSounds) Apply(session);
        }
    }

    private bool ShouldSoftenDiscord() =>
        _config.DiscordBackgroundVolume < 100 && !DiscordSounds.IsDiscord(MediaScrub.ForegroundProcessName());

    public Bucket Classify(string processName, bool isSystemSounds, int pid)
    {
        if (isSystemSounds || pid == 0 || pid == _ownPid) return Bucket.None;
        if (ProcessNames.Contains(_config.ChatProcesses, processName)) return Bucket.Chat;
        if (_config.GameProcess is { } game)
            return string.Equals(game, processName, StringComparison.OrdinalIgnoreCase) ? Bucket.Game : Bucket.None;
        if (ProcessNames.Contains(_config.IgnoreProcesses, processName)) return Bucket.None;
        return Bucket.Game;
    }

    /// <summary>Running apps (not Chat, not ignored, not system sounds) that can be picked as the Game source.</summary>
    public IReadOnlyList<string> GetGameSourceCandidates() =>
        _sessions
            .Where(s => !s.IsSystemSounds && s.ProcessId != 0 && s.ProcessId != _ownPid)
            .Where(s => !ProcessNames.Contains(_config.ChatProcesses, s.ProcessName))
            .Where(s => !ProcessNames.Contains(_config.IgnoreProcesses, s.ProcessName))
            .Select(s => s.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Counts of sessions currently in each bucket (for the tray tooltip/menu).</summary>
    public (int Game, int Chat) BucketCounts()
    {
        int game = 0, chat = 0;
        foreach (var s in _sessions)
        {
            switch (Classify(s.ProcessName, s.IsSystemSounds, s.ProcessId))
            {
                case Bucket.Game: game++; break;
                case Bucket.Chat: chat++; break;
            }
        }
        return (game, chat);
    }

    /// <summary>Changes the default device's master volume. Returns the new level in percent, or -1 on failure.</summary>
    public int AdjustMaster(int deltaPercent) => WithMaster(endpoint =>
    {
        float level = Math.Clamp(endpoint.MasterVolumeLevelScalar + deltaPercent / 100f, 0f, 1f);
        endpoint.MasterVolumeLevelScalar = level;
        if (deltaPercent > 0 && endpoint.Mute) endpoint.Mute = false;
        return (int)Math.Round(level * 100);
    });

    /// <summary>The current master volume in percent, or -1 if there is no output device.</summary>
    public int GetMasterLevel() => WithMaster(endpoint => (int)Math.Round(endpoint.MasterVolumeLevelScalar * 100));

    /// <summary>
    /// Uses the default output's volume through the device already being watched, as looking it up takes over a
    /// millisecond. If that device just went away, finds the new default and tries once more. -1 on failure.
    /// </summary>
    private int WithMaster(Func<AudioEndpointVolume, int> use)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                WatchMasterDevice();
                return _masterDevice is null ? -1 : use(_masterDevice.AudioEndpointVolume);
            }
            catch (Exception ex) when (IsAudioFailure(ex))
            {
                UnwatchMasterDevice();
                if (attempt < 2) continue;
                Log.Write("Reading or changing the master volume failed", ex);
                return -1;
            }
        }
    }

    /// <summary>Changes the default microphone's volume. Returns the new level in percent, or -1 on failure.</summary>
    public int AdjustMic(int deltaPercent)
    {
        try
        {
            using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            var endpoint = device.AudioEndpointVolume;
            float level = Math.Clamp(endpoint.MasterVolumeLevelScalar + deltaPercent / 100f, 0f, 1f);
            endpoint.MasterVolumeLevelScalar = level;
            return (int)Math.Round(level * 100);
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            Log.Write("Mic volume change failed", ex);
            return -1;
        }
    }

    /// <summary>Current default microphone level in percent, or -1 if there is none.</summary>
    public int GetMicLevel()
    {
        try
        {
            using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            return (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            return -1;
        }
    }

    /// <summary>
    /// Changes the volume of the foreground app's audio session(s). Matches by process name, because apps like
    /// Chrome play audio from a helper process rather than the one that owns the window. All matching sessions
    /// are moved to the same new level. Returns null when the foreground app has no audio session.
    /// </summary>
    public AppVolumeResult? AdjustForegroundApp(int deltaPercent)
    {
        string name = MediaScrub.ForegroundProcessName();
        if (name.Length == 0) return null;
        return AdjustApp(name, deltaPercent);
    }

    /// <summary>
    /// Changes the volume of Spotify and of browsers (YouTube; Windows has one volume per browser, not per tab).
    /// Only the ones playing right now are changed, or all of them if none is. Each moves from its own level, so
    /// the difference between them is kept. Empty when none has an audio session.
    /// </summary>
    public IReadOnlyList<AppVolumeResult> AdjustMediaApps(int deltaPercent)
    {
        if (Environment.TickCount64 - _lastRefresh > 500) RefreshSessions();

        var sessions = _sessions
            .Where(s => !s.IsSystemSounds && s.ProcessId != 0 && (IsSpotify(s.ProcessName) || MediaScrub.Browsers.ContainsKey(s.ProcessName)))
            .ToList();
        var playing = sessions.Where(IsPlaying).ToList();
        return (playing.Count > 0 ? playing : sessions)
            .Select(s => s.ProcessName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(IsSpotify)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => AdjustApp(n, deltaPercent) with { App = MediaScrub.Browsers.GetValueOrDefault(n, "Spotify") })
            .Where(r => r.Level >= 0)
            .ToList();
    }

    private static bool IsSpotify(string processName) => string.Equals(processName, "Spotify", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sound is going through the session right now (for a microphone: it is being recorded).</summary>
    private static bool IsPlaying(TrackedSession session)
    {
        try { return session.Control.State == AudioSessionState.AudioSessionStateActive; }
        catch (Exception ex) when (IsAudioFailure(ex)) { return false; }
    }

    /// <summary>Changes the volume of every audio session belonging to the named process (e.g. "Spotify").</summary>
    public AppVolumeResult AdjustApp(string name, int deltaPercent)
    {
        if (Environment.TickCount64 - _lastRefresh > 500) RefreshSessions();

        var matches = _sessions
            .Where(s => !s.IsSystemSounds && s.ProcessId != 0 && string.Equals(s.ProcessName, name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0) return new AppVolumeResult(name, -1);

        float current = 0f;
        foreach (var s in matches)
        {
            try { current = Math.Max(current, s.Control.SimpleAudioVolume.Volume); }
            catch (Exception ex) when (IsAudioFailure(ex)) { }
        }
        // The app can't go above its share of the mix; what is remembered is its level before the mix.
        float share = Share(matches[0]);
        float level = Math.Clamp(current + deltaPercent / 100f, 0f, share);
        _appLevels[name] = ChatMix.BeforeMix(level, share, AppLevel(name));
        bool any = false;
        foreach (var s in matches)
        {
            if (!TrySetVolume(s, level)) continue;
            any = true;
            try { if (deltaPercent > 0 && s.Control.SimpleAudioVolume.Mute) s.Control.SimpleAudioVolume.Mute = false; }
            catch (Exception ex) when (IsAudioFailure(ex)) { }
        }
        return new AppVolumeResult(name, any ? (int)Math.Round(level * 100) : -1);
    }

    /// <summary>Puts every session we changed back to 100%.</summary>
    public void RestoreTouched()
    {
        foreach (var session in _sessions)
        {
            if (_touched.Contains(session.Id)) TrySetVolume(session, AppLevel(session.ProcessName));
        }
        _touched.Clear();
        _known.Clear();
    }

    private void ApplyAll()
    {
        foreach (var session in _sessions)
        {
            _known.Add(session.Id);
            Apply(session);
        }
    }

    private void Apply(TrackedSession session)
    {
        bool soften = _softenDiscord && session.IsDiscordSounds;
        float volume = AppLevel(session.ProcessName) * Share(session);
        if (soften) volume *= _config.DiscordBackgroundVolume / 100f;
        if (soften || Classify(session.ProcessName, session.IsSystemSounds, session.ProcessId) != Bucket.None)
        {
            if (TrySetVolume(session, volume)) _touched.Add(session.Id);
        }
        // A session that used to be in a bucket (e.g. Game Source changed) goes back to its own level.
        else if (_touched.Remove(session.Id)) TrySetVolume(session, volume);
    }

    /// <summary>The part of its own level a session gets at the current balance (1 outside Game and Chat).</summary>
    private float Share(TrackedSession session)
    {
        var (game, chat) = ChatMix.Volumes(Balance);
        return Classify(session.ProcessName, session.IsSystemSounds, session.ProcessId) switch
        {
            Bucket.Game => game,
            Bucket.Chat => chat,
            _ => 1f,
        };
    }

    private float AppLevel(string processName) => _appLevels.GetValueOrDefault(processName, 1f);

    private static bool TrySetVolume(TrackedSession session, float volume)
    {
        try
        {
            if (session.Control.State == AudioSessionState.AudioSessionStateExpired) return false;
            var simple = session.Control.SimpleAudioVolume;
            if (Math.Abs(simple.Volume - volume) > 0.001f) simple.Volume = volume;
            return true;
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            // The session closed between enumeration and update: harmless, it disappears on the next refresh.
            return false;
        }
    }

    private int _devicesVersion = -1; // the DeviceWatcher version _devices was listed at
    private bool _allDevices; // whether _devices was listed with ScanAllOutputDevices

    private void RebuildDevicesIfChanged(bool force)
    {
        int version = _deviceWatcher.Version;
        if (!force && version == _devicesVersion && _config.ScanAllOutputDevices == _allDevices) return;
        _devicesVersion = -1; // until the listing below has worked
        _allDevices = _config.ScanAllOutputDevices;
        bool listed = false;

        List<MMDevice> fresh = new();
        try
        {
            if (_config.ScanAllOutputDevices)
                fresh.AddRange(_enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active));
            else
                fresh.Add(_enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia));
            listed = true;
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            // No output device right now (e.g. headset unplugged). Keep trying on the next poll.
        }

        string signature = string.Join("|", fresh.Select(d => d.ID).OrderBy(id => id, StringComparer.Ordinal));
        if (listed) _devicesVersion = version;
        if (!force && signature == _deviceSignature)
        {
            foreach (var d in fresh) d.Dispose();
            return;
        }

        // The output device changed: undo our changes on the old one before switching.
        RestoreTouched();
        foreach (var d in _devices) d.Dispose();
        _devices.Clear();
        _devices.AddRange(fresh.Select(d => new SessionList(d)));
        _deviceSignature = signature;
        _sessions = new List<TrackedSession>();
    }

    private void RefreshSessions()
    {
        var list = new List<TrackedSession>();
        foreach (var device in _devices)
        {
            try
            {
                list.AddRange(device.Current());
            }
            catch (Exception ex) when (IsAudioFailure(ex))
            {
                // The device went away or the audio service restarted; rebuild on the next poll. The volume
                // notifications may have died with it, so subscribe to those again too.
                _deviceSignature = "";
                UnwatchMasterDevice();
                CheckDevices();
            }
        }

        _sessions = list;
        _lastRefresh = Environment.TickCount64;

        var live = new HashSet<string>(list.Select(s => s.Id), StringComparer.Ordinal);
        _known.IntersectWith(live);
        _touched.IntersectWith(live);
    }

    /// <summary>
    /// A device and the audio sessions on it. Every time Windows lists sessions it leaks a few kilobytes, so they are
    /// listed again only after it reports a new one, plus every 5 minutes in case a report went missing. The sessions in
    /// the list stay up to date by themselves.
    /// </summary>
    private sealed class SessionList : IDisposable
    {
        private const int RelistMs = 300_000;

        private readonly MMDevice _device;
        private List<TrackedSession> _list = new();
        private volatile bool _changed = true; // set on Windows' own threads
        private bool _subscribed;
        private long _listedAt;

        public SessionList(MMDevice device) => _device = device;

        /// <summary>The sessions of apps that are still running. Throws if the device is gone (see IsAudioFailure).</summary>
        public IReadOnlyList<TrackedSession> Current()
        {
            if (_changed || Environment.TickCount64 - _listedAt >= RelistMs) Relist();
            else _list.RemoveAll(IsClosed);
            return _list;
        }

        private bool IsClosed(TrackedSession session)
        {
            try
            {
                if (session.Control.State != AudioSessionState.AudioSessionStateExpired) return false;
            }
            catch (Exception ex) when (IsAudioFailure(ex))
            {
                _changed = true; // unusual; list them again next time
            }
            session.Control.Dispose();
            return true;
        }

        private void Relist()
        {
            _changed = true; // stays so if listing fails
            var manager = _device.AudioSessionManager;
            if (!_subscribed)
            {
                manager.OnSessionCreated += (_, _) => _changed = true;
                _subscribed = true;
            }
            _changed = false; // before listing, so a session created meanwhile isn't missed
            var list = new List<TrackedSession>();
            try
            {
                manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    try
                    {
                        var control = sessions[i];
                        if (control.State == AudioSessionState.AudioSessionStateExpired) continue;
                        string id = control.GetSessionInstanceIdentifier;
                        int pid = (int)control.GetProcessID;
                        bool system = control.IsSystemSoundsSession;
                        string name = ResolveName(id, pid, system);
                        bool discordSounds = DiscordSounds.IsDiscord(name) && DiscordSounds.IsSoundProcess(pid);
                        list.Add(new TrackedSession(control, id, name, pid, system, discordSounds));
                    }
                    catch (Exception ex) when (IsAudioFailure(ex))
                    {
                        // Session vanished mid-enumeration.
                    }
                }
            }
            catch
            {
                _changed = true;
                throw;
            }
            foreach (var old in _list) old.Control.Dispose();
            _list = list;
            _listedAt = Environment.TickCount64;
        }

        public void Dispose()
        {
            foreach (var session in _list) session.Control.Dispose();
            _list = new();
            try { _device.Dispose(); }
            catch (Exception ex) when (IsAudioFailure(ex)) { } // already gone
        }
    }

    private static string ResolveName(string sessionId, int pid, bool isSystemSounds)
    {
        if (isSystemSounds || pid == 0) return "System Sounds";
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception)
        {
            var match = ExeFromIdentifier.Match(sessionId);
            return match.Success ? match.Groups[1].Value : $"PID {pid}";
        }
    }

    // ---- Discord voice chat -------------------------------------------------------------

    private readonly List<SessionList> _microphones = new();
    private int _microphonesVersion = -1; // the DeviceWatcher version _microphones was listed at
    private readonly DeviceWatcher _deviceWatcher = new();

    /// <summary>
    /// Whether Discord is in a voice chat: it is recording from a microphone, any of them, as it can be set to use
    /// another one than Windows does. False if Windows can't say, as can happen right after signing in.
    /// </summary>
    public bool DiscordInVoice()
    {
        ListMicrophonesIfChanged();
        foreach (var microphone in _microphones)
        {
            if (DiscordRecordsFrom(microphone)) return true;
        }
        return false;
    }

    /// <summary>Lists them only after a device change, as listing is slow and holds on to handles until garbage collection.</summary>
    private void ListMicrophonesIfChanged()
    {
        int version = _deviceWatcher.Version;
        if (version == _microphonesVersion) return;
        _microphonesVersion = version;
        foreach (var d in _microphones) d.Dispose();
        _microphones.Clear();
        try
        {
            _microphones.AddRange(_enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => new SessionList(d)));
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            _microphonesVersion = -1; // the audio service isn't ready; try again on the next poll
        }
    }

    private bool DiscordRecordsFrom(SessionList microphone)
    {
        try
        {
            return microphone.Current().Any(s => DiscordSounds.IsDiscord(s.ProcessName) && IsPlaying(s));
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            _microphonesVersion = -1; // this microphone went away; the others still count
            return false;
        }
    }

    /// <summary>
    /// Counts the times audio devices came, went, changed state or became the default. Windows calls it on its own
    /// threads. Whoever keeps devices remembers the version they were listed at, read before listing them.
    /// </summary>
    private sealed class DeviceWatcher : IMMNotificationClient
    {
        private int _version;

        public int Version => Volatile.Read(ref _version);
        public void MarkChanged()
        {
            // Never negative: -1 stands for "not listed".
            if (Interlocked.Increment(ref _version) < 0) Interlocked.Exchange(ref _version, 0);
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => MarkChanged();
        public void OnDeviceAdded(string pwstrDeviceId) => MarkChanged();
        public void OnDeviceRemoved(string deviceId) => MarkChanged();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => MarkChanged();
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }

    // ---- Master volume watch ------------------------------------------------------------

    private MMDevice? _masterDevice;
    private int _masterVersion = -1; // the DeviceWatcher version _masterDevice was looked up at
    private long _lastMasterChange;

    /// <summary>When the master volume last changed or was muted, by anything (Environment.TickCount64).</summary>
    public long LastMasterChange => Interlocked.Read(ref _lastMasterChange);

    /// <summary>False while there is no output device to watch, so <see cref="LastMasterChange"/> says nothing.</summary>
    public bool WatchingMaster => _masterDevice is not null;

    /// <summary>
    /// Raised whenever the default output's master volume changes, however it changed (the dial in
    /// pass-through mode, the keyboard, the Windows flyout). Raised on a COM thread, not the UI thread.
    /// </summary>
    public event Action? MasterVolumeChanged;

    /// <summary>Subscribes to the default output's volume notifications, following default-device changes.</summary>
    private void WatchMasterDevice()
    {
        int version = _deviceWatcher.Version;
        if (_masterDevice is not null && version == _masterVersion) return;

        MMDevice device;
        try
        {
            device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            UnwatchMasterDevice();
            return;
        }
        if (_masterDevice is not null && _masterDevice.ID == device.ID)
        {
            device.Dispose();
            _masterVersion = version;
            return;
        }
        UnwatchMasterDevice();
        try
        {
            device.AudioEndpointVolume.OnVolumeNotification += OnMasterNotification;
            _masterDevice = device;
            _masterVersion = version;
        }
        catch (Exception ex) when (IsAudioFailure(ex))
        {
            Log.Write("Watching master volume failed", ex);
            device.Dispose();
        }
    }

    private void UnwatchMasterDevice()
    {
        if (_masterDevice is not { } device) return;
        _masterDevice = null;
        try
        {
            device.AudioEndpointVolume.OnVolumeNotification -= OnMasterNotification;
            device.Dispose();
        }
        catch (Exception ex) when (IsAudioFailure(ex)) { } // already gone
    }

    private void OnMasterNotification(AudioVolumeNotificationData data)
    {
        Interlocked.Exchange(ref _lastMasterChange, Environment.TickCount64);
        MasterVolumeChanged?.Invoke();
    }

    public void Dispose()
    {
        UnwatchMasterDevice();
        foreach (var d in _devices) d.Dispose();
        _devices.Clear();
        _enumerator.UnregisterEndpointNotificationCallback(_deviceWatcher);
        foreach (var d in _microphones) d.Dispose();
        _microphones.Clear();
        _enumerator.Dispose();
    }
}
