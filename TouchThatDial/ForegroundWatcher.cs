using System.Runtime.InteropServices;

namespace TouchThatDial;

/// <summary>Raises <see cref="Changed"/> on the creating (UI) thread whenever another window comes to the front.</summary>
internal sealed class ForegroundWatcher : IDisposable
{
    private readonly WinEventProc _proc; // kept in a field so the callback isn't garbage collected
    private IntPtr _hook;

    public event Action? Changed;

    public ForegroundWatcher()
    {
        _proc = (_, _, _, _, _, _, _) => Changed?.Invoke();
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (_hook == IntPtr.Zero) Log.Write("Watching the foreground window failed; it is checked on each session refresh instead");
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }

    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
