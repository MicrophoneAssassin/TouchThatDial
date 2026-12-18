using System.Diagnostics;
using System.Runtime.InteropServices;
using static TouchThatDial.NativeMethods;

namespace TouchThatDial;

/// <summary>
/// Sends seek keystrokes to the foreground window. The key set depends on the foreground process:
/// browsers (YouTube) use Left/Right (5 s) and J/L (10 s); VLC uses Shift+Left/Right (short) and
/// Alt+Left/Right (medium); anything else gets plain Left/Right.
/// </summary>
internal static class MediaScrub
{
    private const ushort VK_LEFT = 0x25, VK_RIGHT = 0x27, VK_J = 0x4A, VK_L = 0x4C;
    private const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc" };

    private static long _lastTick;

    /// <summary>Seeks in the foreground player. Returns a short description for the HUD (e.g. "VLC  ·  -3s").</summary>
    public static string Seek(bool forward)
    {
        string proc = ForegroundProcessName();
        long now = Environment.TickCount64;
        bool fast = now - _lastTick < 150; // quick turning escalates to the bigger jump
        _lastTick = now;

        string label;
        if (string.Equals(proc, "vlc", StringComparison.OrdinalIgnoreCase))
        {
            ushort mod = fast ? (ushort)VK_MENU : (ushort)VK_SHIFT; // Alt = medium (10 s), Shift = short (3 s)
            Send(forward ? VK_RIGHT : VK_LEFT, mod);
            label = $"VLC  ·  {(forward ? "+" : "-")}{(fast ? 10 : 3)}s";
        }
        else if (Browsers.Contains(proc))
        {
            Send(fast ? (forward ? VK_L : VK_J) : (forward ? VK_RIGHT : VK_LEFT), 0);
            label = $"{(forward ? "+" : "-")}{(fast ? 10 : 5)}s";
        }
        else
        {
            Send(forward ? VK_RIGHT : VK_LEFT, 0);
            label = forward ? "forward" : "back";
        }
        return label;
    }

    public static void PlayPause() => Send(VK_MEDIA_PLAY_PAUSE, 0);

    private static string ForegroundProcessName()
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

    private static void Send(ushort vk, ushort modifier)
    {
        var inputs = new List<INPUT>();
        if (modifier != 0) inputs.Add(Key(modifier, up: false));
        inputs.Add(Key(vk, up: false));
        inputs.Add(Key(vk, up: true));
        if (modifier != 0) inputs.Add(Key(modifier, up: true));
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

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
