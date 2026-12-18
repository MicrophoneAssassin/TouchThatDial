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
    MicUp,
    MicDown,
    MediaForward,
    MediaBack,
    MediaPlayPause,
}

/// <summary>What the hook tells the app while the mode picker (a ModePicker button) is in use.</summary>
internal enum PickerSignal
{
    /// <summary>The button went down: show the picker.</summary>
    Open,
    /// <summary>Dial turned clockwise.</summary>
    Next,
    /// <summary>Dial turned counter-clockwise.</summary>
    Previous,
    /// <summary>Apply the highlighted mode and close the picker.</summary>
    Confirm,
    /// <summary>The button was only tapped, not held: the picker stays open until confirmed.</summary>
    Stuck,
}

/// <summary>A button binding resolved to a virtual-key code and modifier mask.</summary>
internal readonly record struct ResolvedBinding(int Vk, uint Modifiers, ButtonAction Action, bool DialOnly, string Spec);

/// <summary>Two buttons pressed together, each resolved to a virtual-key code and modifier mask.</summary>
internal readonly record struct ResolvedChord(int VkA, uint ModsA, int VkB, uint ModsB, ButtonAction Action, bool DialOnly);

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

    // Mode picker state. A press shorter than this counts as a tap (the D100H sends its keys as instant taps).
    private const uint PickerTapMs = 300;
    private bool _pickerOpen;
    private int _pickerHeldVk = -1;
    private uint _pickerDownTime;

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

    public bool MediaPressPlayPause { get; set; } = true;

    public WheelPressAction WheelPress { get; set; } = WheelPressAction.CycleMode;

    /// <summary>Diagnostics: write every key press the hook sees to log.txt.</summary>
    public bool LogKeys { get; set; }

    public IReadOnlyList<ResolvedBinding> Bindings { get; set; } = Array.Empty<ResolvedBinding>();

    public IReadOnlyList<ResolvedChord> Chords { get; set; } = Array.Empty<ResolvedChord>();

    /// <summary>Both buttons of a chord must go down within this many ms of each other.</summary>
    public uint ChordWindowMs { get; set; } = 400;

    // The first half of a chord that is waiting for its other half: which chord, which side, and when.
    private int _chordIndex = -1;
    private bool _chordSideA;
    private uint _chordTime;

    public event Action<DialAction>? ActionRequested;

    public event Action<ButtonAction>? ButtonPressed;

    /// <summary>Raised when a HoldForMaster button goes down (true) or up (false).</summary>
    public event Action<bool>? HoldChanged;

    /// <summary>Raised while a ModePicker button is in use (open, dial turns, confirm).</summary>
    public event Action<PickerSignal>? PickerInput;

    /// <summary>True while the mode picker is open; the dial then steps through modes instead of changing volume.</summary>
    public bool PickerOpen => _pickerOpen;

    /// <summary>Closes the picker without raising anything (the app calls this when it finishes or cancels).</summary>
    public void ClosePicker()
    {
        _pickerOpen = false;
        _pickerHeldVk = -1;
    }

    private void Signal(PickerSignal signal) => _ui.Post(_ => PickerInput?.Invoke(signal), null);

    private void ConfirmPicker()
    {
        _pickerOpen = false;
        _pickerHeldVk = -1;
        Signal(PickerSignal.Confirm);
    }

    public bool IsLearning => _learn is not null;

    /// <summary>
    /// Settings → Measure: every dial key is swallowed and reported through MeasureInput instead
    /// (+1 turn up, -1 turn down, 0 wheel press), whatever the mode, and even while paused.
    /// </summary>
    public bool Measuring { get; set; }

    public event Action<int>? MeasureInput;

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
        _chordIndex = -1;
        ClosePicker();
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

        if (LogKeys)
        {
            string line = $"Key {(keyDown ? "DOWN" : "up  ")} @{data.time}ms: {(Keys)vk} (vk 0x{vk:X2}, scan 0x{data.scanCode:X2}, flags 0x{data.flags:X2}{(injected ? ", injected" : "")})";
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
            if (vk == _pickerHeldVk)
            {
                _pickerHeldVk = -1;
                if (_pickerOpen)
                {
                    // A real hold confirms on release; a quick tap leaves the picker open for the next tap.
                    if (unchecked(data.time - _pickerDownTime) >= PickerTapMs) ConfirmPicker();
                    else Signal(PickerSignal.Stuck);
                }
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

        // Settings → Measure: count the dial's detents and let nothing else see them.
        if (Measuring && KeySpec.IsVolumeKey(vk))
        {
            if (keyDown)
            {
                int signal = vk == VK_VOLUME_UP ? 1 : vk == VK_VOLUME_DOWN ? -1 : 0;
                _ui.Post(_ => MeasureInput?.Invoke(signal), null);
            }
            return (IntPtr)1;
        }

        // Two-button combos: swallow both buttons; fire when the second one follows the first quickly enough.
        if (candidateButton && keyDown && Chords.Count > 0 && TryMatchChord(vk, injected, out int chordIndex, out bool sideA))
        {
            if (Bypassed) return CallNextHookEx(_hook, nCode, wParam, lParam);

            if (_swallowedDown.Add(vk)) // not an auto-repeat
            {
                bool completes = _chordIndex == chordIndex && _chordSideA != sideA
                                 && unchecked(data.time - _chordTime) <= ChordWindowMs;
                if (completes)
                {
                    _chordIndex = -1;
                    var action = Chords[chordIndex].Action;
                    _ui.Post(_ => ButtonPressed?.Invoke(action), null);
                }
                else
                {
                    _chordIndex = chordIndex;
                    _chordSideA = sideA;
                    _chordTime = data.time;
                }
            }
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
                else if (binding.Action == ButtonAction.ModePicker)
                {
                    if (_pickerOpen)
                    {
                        ConfirmPicker(); // second tap while the picker is open
                    }
                    else
                    {
                        _pickerOpen = true;
                        _pickerHeldVk = vk;
                        _pickerDownTime = data.time;
                        Signal(PickerSignal.Open);
                    }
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
            // Mode picker open: turns step through the modes, a wheel press confirms. Nothing reaches Windows.
            if (_pickerOpen)
            {
                if (keyDown)
                {
                    if (vk == VK_VOLUME_MUTE) ConfirmPicker();
                    else Signal(vk == VK_VOLUME_UP ? PickerSignal.Next : PickerSignal.Previous);
                }
                return (IntPtr)1;
            }

            if (EffectiveMode == DialMode.Media)
            {
                if (keyDown)
                {
                    if (vk == VK_VOLUME_MUTE)
                    {
                        if (MediaPressPlayPause) Raise(DialAction.MediaPlayPause);
                        else _ui.Post(_ => ButtonPressed?.Invoke(ButtonAction.CycleMode), null);
                    }
                    else Raise(vk == VK_VOLUME_UP ? DialAction.MediaForward : DialAction.MediaBack);
                }
                return (IntPtr)1;
            }

            // Wheel press (Volume Mute) cycles modes, in every mode, so it can always leave Master Volume.
            if (vk == VK_VOLUME_MUTE && WheelPress == WheelPressAction.CycleMode)
            {
                if (keyDown) _ui.Post(_ => ButtonPressed?.Invoke(ButtonAction.CycleMode), null);
                return (IntPtr)1;
            }

            if (EffectiveMode == DialMode.Mic)
            {
                // Mic mode: turning scales the capture level; the wheel press (Mute) is swallowed (no mute toggle).
                if (keyDown && vk != VK_VOLUME_MUTE) Raise(vk == VK_VOLUME_UP ? DialAction.MicUp : DialAction.MicDown);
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

    private bool TryMatchChord(int vk, bool injected, out int index, out bool sideA)
    {
        uint? held = null;
        for (int i = 0; i < Chords.Count; i++)
        {
            var c = Chords[i];
            if (c.DialOnly && !injected) continue;
            bool isA = c.VkA == vk, isB = c.VkB == vk;
            if (!isA && !isB) continue;
            held ??= KeySpec.HeldModifiers();
            if (isA && c.ModsA == held) { index = i; sideA = true; return true; }
            if (isB && c.ModsB == held) { index = i; sideA = false; return true; }
        }
        index = -1;
        sideA = false;
        return false;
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
