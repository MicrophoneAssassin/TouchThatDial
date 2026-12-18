using System.ComponentModel;
using System.Runtime.InteropServices;
using static TouchThatDial.NativeMethods;

namespace TouchThatDial;

internal enum DialAction
{
    TowardGame,
    TowardChat,
    Reset,
    MasterUp,
    MasterDown,
}

/// <summary>A button binding resolved to a virtual-key code and modifier mask.</summary>
internal readonly record struct ResolvedBinding(int Vk, uint Modifiers, ButtonAction Action, bool DialOnly, string Spec);

/// <summary>
/// Global WH_KEYBOARD_LL hook. It swallows the media volume keys and turns them into ChatMix or
/// master-volume actions depending on the current mode, and it swallows the keys bound to the dial's
/// buttons. The callback runs on the installing (UI) thread and must return quickly, so all real work
/// is posted back to the UI message loop instead of being done inside the hook.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private readonly LowLevelKeyboardProc _proc; // keep a reference so the GC never collects the delegate
    private readonly SynchronizationContext _ui;
    private readonly HashSet<int> _swallowedDown = new(); // keys whose press we took, so we also take the release
    private IntPtr _hook;
    private Action<string?, bool>? _learn;
    private int _holdVk = -1;

    public KeyboardHook()
    {
        _proc = HookCallback;
        _ui = SynchronizationContext.Current
              ?? throw new InvalidOperationException("KeyboardHook must be created on the UI thread.");
    }

    /// <summary>When true every key passes straight through to Windows (except a TogglePause button).</summary>
    public bool Bypassed { get; set; }

    /// <summary>The latched mode (set by the app when a mode button is pressed).</summary>
    public DialMode Mode { get; set; } = DialMode.ChatMix;

    /// <summary>True while a HoldForMaster button is held down.</summary>
    public bool HoldingMaster => _holdVk != -1;

    public DialMode EffectiveMode => HoldingMaster ? DialMode.Master : Mode;

    public MasterVolumeMethod MasterMethod { get; set; } = MasterVolumeMethod.PassThrough;

    public bool ShiftForMaster { get; set; }

    public WheelPressAction WheelPress { get; set; } = WheelPressAction.CycleMode;

    /// <summary>Diagnostics: write every key press the hook sees to log.txt.</summary>
    public bool LogKeys { get; set; }

    public IReadOnlyList<ResolvedBinding> Bindings { get; set; } = Array.Empty<ResolvedBinding>();

    public event Action<DialAction>? ActionRequested;

    public event Action<ButtonAction>? ButtonPressed;

    /// <summary>Raised when a HoldForMaster button goes down (true) or up (false).</summary>
    public event Action<bool>? HoldChanged;

    public bool IsLearning => _learn is not null;

    public void Install()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install the low-level keyboard hook.");
    }

    public void Uninstall()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _swallowedDown.Clear();
        _holdVk = -1;
    }

    /// <summary>Windows can silently drop a slow LL hook (e.g. after sleep); re-installing is cheap.</summary>
    public void Reinstall()
    {
        Uninstall();
        Install();
    }

    /// <summary>
    /// Captures the next key press (other than volume keys and bare modifiers) and reports it as a key spec
    /// such as "F13" or "Ctrl+Shift+F1". Esc reports null (cancelled). The captured key is swallowed.
    /// </summary>
    public void BeginLearn(Action<string?, bool> onCaptured) => _learn = onCaptured; // (spec, wasInjected)

    public void CancelLearn() => _learn = null;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return CallNextHookEx(_hook, nCode, wParam, lParam);

        var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        int vk = (int)data.vkCode;
        int msg = wParam.ToInt32();
        bool keyDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
        bool injected = (data.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0;

        if (LogKeys && keyDown)
        {
            string line = $"Key seen: {(Keys)vk} (vk 0x{vk:X2}, scan 0x{data.scanCode:X2}, flags 0x{data.flags:X2}{(injected ? ", injected" : "")})";
            _ui.Post(_ => Log.Write(line), null); // file I/O off the hook path
        }

        // Note: injected keys are NOT skipped. Windows delivers the D100H's media keys as injected input
        // (flags 0x11, scan 0), and this app never injects keys itself, so there is no loop to guard against.

        // Release of a key whose press we swallowed: swallow it too.
        if (!keyDown && _swallowedDown.Remove(vk))
        {
            if (vk == _holdVk)
            {
                _holdVk = -1;
                _ui.Post(_ => HoldChanged?.Invoke(false), null);
            }
            return (IntPtr)1;
        }

        bool candidateButton = !KeySpec.IsModifierKey(vk) && !KeySpec.IsVolumeKey(vk);

        // "Press the button you want to assign"
        if (_learn is { } learn && keyDown && candidateButton)
        {
            _learn = null;
            _swallowedDown.Add(vk);
            string? spec = vk == VK_ESCAPE ? null : KeySpec.Format(KeySpec.HeldModifiers(), (Keys)vk);
            _ui.Post(_ => learn(spec, injected), null);
            return (IntPtr)1;
        }

        // Dial buttons
        if (candidateButton && keyDown && Bindings.Count > 0 && TryMatchBinding(vk, injected, out var binding))
        {
            if (Bypassed && binding.Action != ButtonAction.TogglePause)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            bool autoRepeat = !_swallowedDown.Add(vk);
            if (!autoRepeat)
            {
                if (binding.Action == ButtonAction.HoldForMaster)
                {
                    _holdVk = vk;
                    _ui.Post(_ => HoldChanged?.Invoke(true), null);
                }
                else
                {
                    var action = binding.Action;
                    _ui.Post(_ => ButtonPressed?.Invoke(action), null);
                }
            }
            return (IntPtr)1;
        }

        // The dial itself
        if (!Bypassed && KeySpec.IsVolumeKey(vk))
        {
            // Wheel press (Volume Mute) cycles modes, in every mode, so it can always leave Master Volume.
            if (vk == VK_VOLUME_MUTE && WheelPress == WheelPressAction.CycleMode)
            {
                if (keyDown) _ui.Post(_ => ButtonPressed?.Invoke(ButtonAction.CycleMode), null);
                return (IntPtr)1;
            }

            bool master = EffectiveMode == DialMode.Master
                          || (ShiftForMaster && (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0);

            if (master)
            {
                // PassThrough, or Mute in any master mode: let Windows handle it normally.
                if (MasterMethod == MasterVolumeMethod.PassThrough || vk == VK_VOLUME_MUTE)
                    return CallNextHookEx(_hook, nCode, wParam, lParam);

                if (keyDown) Raise(vk == VK_VOLUME_UP ? DialAction.MasterUp : DialAction.MasterDown);
                return (IntPtr)1;
            }

            if (keyDown)
            {
                Raise(vk switch
                {
                    VK_VOLUME_DOWN => DialAction.TowardGame,
                    VK_VOLUME_UP => DialAction.TowardChat,
                    _ => DialAction.Reset,
                });
            }

            // Swallow both key-down and key-up so Windows never sees the keystroke.
            return (IntPtr)1;
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private bool TryMatchBinding(int vk, bool injected, out ResolvedBinding match)
    {
        uint? held = null;
        foreach (var b in Bindings)
        {
            if (b.Vk != vk || (b.DialOnly && !injected)) continue;
            held ??= KeySpec.HeldModifiers();
            if (b.Modifiers == held)
            {
                match = b;
                return true;
            }
        }
        match = default;
        return false;
    }

    private void Raise(DialAction action) => _ui.Post(_ => ActionRequested?.Invoke(action), null);

    public void Dispose() => Uninstall();
}
