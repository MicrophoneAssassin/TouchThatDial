using System.Runtime.InteropServices;
using static TouchThatDial.NativeMethods;

namespace TouchThatDial;

/// <summary>Message-only window that owns a RegisterHotKey registration (e.g. Ctrl+Alt+M).</summary>
internal sealed class HotKeyWindow : NativeWindow, IDisposable
{
    private const int HotKeyId = 0x7A11;
    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private bool _registered;

    public HotKeyWindow() => CreateHandle(new CreateParams { Parent = HWND_MESSAGE, Caption = "TouchThatDial.HotKey" });

    public event Action? Pressed;

    /// <summary>Registers the hotkey described by e.g. "Ctrl+Alt+M". Empty spec just unregisters.</summary>
    public bool Register(string spec, out string? error)
    {
        Unregister();
        error = null;
        if (string.IsNullOrWhiteSpace(spec)) return true;

        if (!KeySpec.TryParse(spec, out uint modifiers, out Keys key) || modifiers == 0)
        {
            error = $"\"{spec}\" is not a valid hotkey (example: Ctrl+Alt+M).";
            return false;
        }

        if (!RegisterHotKey(Handle, HotKeyId, modifiers | MOD_NOREPEAT, (uint)key))
        {
            error = $"{spec} is already in use by another app (error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        _registered = true;
        return true;
    }

    public void Unregister()
    {
        if (!_registered) return;
        UnregisterHotKey(Handle, HotKeyId);
        _registered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotKeyId)
        {
            Pressed?.Invoke();
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }
}
