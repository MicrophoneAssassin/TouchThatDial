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
    /// <summary>A turn left to Windows (MasterVolumeMethod PassThrough). The app only checks that Windows acted on it.</summary>
    MasterPassedUp,
    MasterPassedDown,
    MicUp,
    MicDown,
    MediaForward,
    MediaBack,
    AppUp,
    AppDown,
    SpotifyUp,
    SpotifyDown,
    OutputNext,
    OutputPrevious,
    GrooveUp,
    GrooveDown,
    PatternNext,
    PatternPrevious,
    GrooveSwitchAxis,
    PanelNext,
    PanelPrevious,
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
/// buttons. The hook has a thread of its own, so audio calls and drawing on the UI thread never hold up typing.
/// All real work is posted to the UI message loop; state shared between the two threads is guarded by _gate.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private readonly LowLevelKeyboardProc _proc; // keep a reference so the GC never collects the delegate
    private readonly SynchronizationContext _ui;
    private readonly object _gate = new();
    private Thread? _thread;
    private SynchronizationContext? _hookContext;
    // Keys whose press we took, so we also take the release: vk → time of the latest press or auto-repeat.
    private readonly Dictionary<int, uint> _swallowedDown = new();
    private IntPtr _hook;
    private Action<string?, bool>? _learn;
    private int _holdVk = -1;
    private bool _spotifyOn;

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

    /// <summary>True while Spotify volume is switched on by a ToggleSpotify button.</summary>
    public bool SpotifyOn => _spotifyOn;

    public DialMode EffectiveMode => HoldingMaster ? DialMode.Master : Mode;

    public MasterVolumeMethod MasterMethod { get; set; } = MasterVolumeMethod.PassThrough;

    public bool ShiftForMaster { get; set; }

    public WheelPressAction WheelPress { get; set; } = WheelPressAction.CycleMode;

    /// <summary>When the dial or one of its buttons was last used (Environment.TickCount64).</summary>
    public long LastUsed { get; private set; } = Environment.TickCount64;

    /// <summary>Counts as using the dial, e.g. a mode picked from the tray menu.</summary>
    public void Touch() => LastUsed = Environment.TickCount64;

    /// <summary>Switches Spotify / YouTube volume off without announcing it.</summary>
    public void SpotifyOff()
    {
        lock (_gate) _spotifyOn = false;
    }

    /// <summary>Diagnostics: write every key press the hook sees to log.txt.</summary>
    public bool LogKeys { get; set; }

    private IReadOnlyList<ResolvedBinding> _bindings = Array.Empty<ResolvedBinding>();
    private IReadOnlyList<ResolvedChord> _chords = Array.Empty<ResolvedChord>();

    public IReadOnlyList<ResolvedBinding> Bindings
    {
        get => _bindings;
        set { lock (_gate) _bindings = value; }
    }

    public IReadOnlyList<ResolvedChord> Chords
    {
        get => _chords;
        set { lock (_gate) { _chords = value; _chordIndex = -1; } }
    }

    /// <summary>Both buttons of a chord must go down within this many ms of each other.</summary>
    public uint ChordWindowMs { get; set; } = 400;

    /// <summary>
    /// The D100H's side buttons send Ctrl+C/V/Y/Z as ordinary (non-injected) keystrokes with real scan codes, so
    /// they can't be told from the keyboard by flags. What does differ is timing: the device presses Ctrl and the
    /// letter within ~16 ms of each other, while a person holds the modifier noticeably longer first. A modified
    /// key whose most recent modifier went down within this many ms counts as coming from the dial. 0 = off.
    /// </summary>
    public uint DialShortcutMaxGapMs { get; set; }

    // Modifier keys currently held: vk → (time of the real press, time of the latest press or auto-repeat).
    private readonly Dictionary<int, (uint First, uint Last)> _modDown = new();

    // Auto-repeat of a held key arrives well inside this; a gap longer than it means a new press (or a lost key-up).
    private const uint RepeatGapMs = 1500;

    /// <summary>
    /// Notes that a press is kept from other apps. False if it is only the key's auto-repeat. The release doesn't always
    /// arrive (the dial, the lock screen), so after a pause it counts as a new press; otherwise the button would stay dead.
    /// </summary>
    private bool TakePress(int vk, uint time)
    {
        bool repeat = IsRepeatOfTaken(vk, time);
        _swallowedDown[vk] = time;
        return !repeat;
    }

    private bool IsRepeatOfTaken(int vk, uint time) =>
        _swallowedDown.TryGetValue(vk, out uint last) && unchecked(time - last) <= RepeatGapMs;

    private void TrackModifier(int vk, bool keyDown, uint time)
    {
        if (!keyDown)
        {
            _modDown.Remove(vk);
            return;
        }
        if (_modDown.TryGetValue(vk, out var held) && unchecked(time - held.Last) <= RepeatGapMs)
            _modDown[vk] = (held.First, time); // auto-repeat: keep the original press time
        else
            _modDown[vk] = (time, time);
    }

    /// <summary>Milliseconds since the most recently pressed modifier went down, or null if none is held.</summary>
    private uint? ModifierGap(uint time)
    {
        uint? gap = null;
        foreach (var held in _modDown.Values)
        {
            uint g = unchecked(time - held.First);
            if (gap is null || g < gap) gap = g;
        }
        return gap;
    }

    // The first half of a chord that is waiting for its other half: which chord, which side, and when.
    private int _chordIndex = -1;
    private bool _chordSideA;
    private uint _chordTime;

    public event Action<DialAction>? ActionRequested;

    public event Action<ButtonAction>? ButtonPressed;

    /// <summary>The knob was pressed, when that switches modes (WheelPress CycleMode).</summary>
    public event Action? KnobPressed;

    /// <summary>Raised when a HoldForMaster button goes down (true) or up (false).</summary>
    public event Action<bool>? HoldChanged;

    /// <summary>Raised when a ToggleSpotify button switches Spotify volume on (true) or off (false).</summary>
    public event Action<bool>? SpotifyHoldChanged;

    /// <summary>Raised while a ModePicker button is in use (open, dial turns, confirm).</summary>
    public event Action<PickerSignal>? PickerInput;

    /// <summary>True while the mode picker is open; the dial then steps through modes instead of changing volume.</summary>
    public bool PickerOpen => _pickerOpen;

    /// <summary>Closes the picker without raising anything (the app calls this when it finishes or cancels).</summary>
    public void ClosePicker()
    {
        lock (_gate)
        {
            _pickerOpen = false;
            _pickerHeldVk = -1;
        }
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
        StartThread();
        _hookContext!.Send(_ =>
        {
            if (_hook != IntPtr.Zero) return;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install the low-level keyboard hook.");
        }, null);
    }

    public void Uninstall() => _hookContext?.Send(_ =>
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        lock (_gate)
        {
            _swallowedDown.Clear();
            _modDown.Clear();
            _holdVk = -1;
            _spotifyOn = false;
            _chordIndex = -1;
            ClosePicker();
        }
    }, null);

    /// <summary>Starts the thread Windows calls the hook on. It only pumps messages and runs the callback.</summary>
    private void StartThread()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _hookContext = new WindowsFormsSynchronizationContext();
            ready.Set();
            Application.Run();
        })
        { IsBackground = true, Name = "Keyboard hook", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    /// <summary>
    /// Puts this hook ahead of the ones other apps have installed since: Windows calls the newest first, and a player
    /// can take the media keys with a hook of its own. Keeps all state, unlike <see cref="Reinstall"/>.
    /// </summary>
    public void MoveToFront()
    {
        _lastRefresh = Environment.TickCount64;
        _hookContext?.Send(_ =>
        {
            if (_hook == IntPtr.Zero) return;
            IntPtr newest = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (newest == IntPtr.Zero) return; // keep the one we have
            UnhookWindowsHookEx(_hook);
            _hook = newest;
        }, null);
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
    public void BeginLearn(Action<string?, bool> onCaptured) // (spec, wasInjected)
    {
        lock (_gate) _learn = onCaptured;
    }

    public void CancelLearn()
    {
        lock (_gate) _learn = null;
    }

    private const int RefreshMs = 60_000;
    private long _lastRefresh = Environment.TickCount64;

    /// <summary>
    /// Re-installs the hook once a minute. Windows drops one that ever answers too slowly (the PC was overloaded, say)
    /// without telling the app, which would leave the dial dead until a restart. Call it regularly.
    /// </summary>
    public void KeepAlive()
    {
        if (Environment.TickCount64 - _lastRefresh >= RefreshMs) MoveToFront();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                bool keyDown = wParam.ToInt32() is WM_KEYDOWN or WM_SYSKEYDOWN;
                int vk = (int)data.vkCode;
                lock (_gate)
                {
                    if (HandleKey(data, vk, keyDown)) return (IntPtr)1;
                    // Other apps see this press, so they must see its release too. A held button still needs its own.
                    if (keyDown && vk != _holdVk && vk != _pickerHeldVk) _swallowedDown.Remove(vk);
                }
            }
            catch (Exception ex)
            {
                // Nothing on this thread would catch it. Let the key through.
                _ui.Post(_ => Log.Write("Keyboard hook failed", ex), null);
            }
        }
        // Outside the lock: other apps' hooks can be slow, and the UI thread would wait for them too.
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>Acts on a key. True = keep it from Windows and other apps.</summary>
    private bool HandleKey(in KBDLLHOOKSTRUCT data, int vk, bool keyDown)
    {
        bool injected = (data.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0;

        bool isModifier = KeySpec.IsModifierKey(vk);
        if (isModifier) TrackModifier(vk, keyDown, data.time);

        // "From the dial": injected (the dial, wheel and top buttons), or a modified key whose modifier went down
        // only a moment earlier (the side buttons' Ctrl+C/V/Y/Z; a person's Ctrl+V has a much longer gap).
        uint? modGap = !isModifier && keyDown ? ModifierGap(data.time) : null;
        bool fromDial = injected || (DialShortcutMaxGapMs > 0 && modGap <= DialShortcutMaxGapMs);

        if (LogKeys)
        {
            string gapNote = modGap is uint g ? $", +{g}ms after modifier{(fromDial && !injected ? " → dial" : "")}" : "";
            string line = $"Key {(keyDown ? "DOWN" : "up  ")} @{data.time}ms: {(Keys)vk} " +
                          $"(vk 0x{vk:X2}, scan 0x{data.scanCode:X2}, flags 0x{data.flags:X2}{(injected ? ", injected" : "")}{gapNote})";
            _ui.Post(_ => Log.Write(line), null); // file I/O off the hook path
        }

        // Note: injected keys are NOT skipped. Windows delivers the D100H's media keys as injected input
        // (flags 0x11, scan 0). The only keys this app injects (MediaScrub, GrooveBox) are not volume
        // keys, so they cannot loop.

        if (keyDown && KeySpec.IsVolumeKey(vk)) Touch(); // including turns passed through to Windows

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
            return true;
        }

        bool candidateButton = !KeySpec.IsModifierKey(vk) && !KeySpec.IsVolumeKey(vk);

        // "Press the button you want to assign"
        if (_learn is { } learn && keyDown && candidateButton)
        {
            _learn = null;
            TakePress(vk, data.time);
            string? spec = vk == VK_ESCAPE ? null : KeySpec.Format(KeySpec.HeldModifiers(), (Keys)vk);
            _ui.Post(_ => learn(spec, fromDial), null);
            return true;
        }

        // Settings → Measure: count the dial's detents and let nothing else see them.
        if (Measuring && KeySpec.IsVolumeKey(vk))
        {
            if (keyDown)
            {
                int signal = vk == VK_VOLUME_UP ? 1 : vk == VK_VOLUME_DOWN ? -1 : 0;
                _ui.Post(_ => MeasureInput?.Invoke(signal), null);
            }
            return true;
        }

        // Two-button combos: swallow both buttons; fire when the second one follows the first quickly enough.
        // A key that also has its own button binding (e.g. Ctrl+Y = Mode Picker, and Ctrl+V + Ctrl+Y = Reset)
        // only acts as the combo when it finishes one; pressed on its own it falls through to its binding.
        if (candidateButton && keyDown && Chords.Count > 0 && TryMatchChord(vk, fromDial, out int chordIndex, out bool sideA)
            && (CompletesChord(chordIndex, sideA, data.time) || Bindings.Count == 0 || !TryMatchBinding(vk, fromDial, out _)))
        {
            if (Bypassed) return false;
            Touch();

            if (TakePress(vk, data.time)) // not an auto-repeat
            {
                if (CompletesChord(chordIndex, sideA, data.time))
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
            return true;
        }

        // Dial buttons
        if (candidateButton && keyDown && Bindings.Count > 0 && TryMatchBinding(vk, fromDial, out var binding))
        {
            if (Bypassed && binding.Action != ButtonAction.TogglePause)
                return false;
            Touch();

            bool autoRepeat = !TakePress(vk, data.time);
            if (!autoRepeat)
            {
                if (binding.Action == ButtonAction.HoldForMaster)
                {
                    _holdVk = vk;
                    _ui.Post(_ => HoldChanged?.Invoke(true), null);
                }
                else if (binding.Action == ButtonAction.ToggleSpotify)
                {
                    // Over the open mode picker it always switches on, and takes the dial from the picker.
                    _spotifyOn = _pickerOpen || !_spotifyOn;
                    ClosePicker();
                    bool on = _spotifyOn;
                    _ui.Post(_ => SpotifyHoldChanged?.Invoke(on), null);
                }
                else if (binding.Action == ButtonAction.ModePicker)
                {
                    if (_pickerOpen)
                    {
                        ConfirmPicker(); // second tap while the picker is open
                    }
                    else
                    {
                        _spotifyOn = false; // the picker takes the dial back from Spotify / YouTube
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
            return true;
        }

        // GrooveBox mode: the media keys (the dial's top buttons) work the groovebox while it's in front. A keyboard's do
        // too: many keyboards' media keys also arrive as injected, so the flag can't tell them apart. Buttons assigned to
        // something else were handled above. The knob press switches the axis, unless the picker needs it to confirm or
        // Mute is left to Windows; in any other window it still cycles modes, so it can always get out of this one.
        if (!Bypassed && keyDown && !_spotifyOn && EffectiveMode == DialMode.GrooveBox
            && (vk != VK_VOLUME_MUTE || (!_pickerOpen && WheelPress != WheelPressAction.PassThrough))
            && GrooveButton(vk) is { } groove && GrooveBox.InFront)
        {
            Touch();
            // Every knob press counts, as when it cycles modes: waiting for its release left later presses ignored.
            if (vk == VK_VOLUME_MUTE || TakePress(vk, data.time)) Raise(groove); // not an auto-repeat
            return true;
        }

        // The dial itself
        if (!Bypassed && KeySpec.IsVolumeKey(vk))
        {
            // Mode picker open: turns step through the modes, a wheel press confirms. Nothing reaches Windows.
            if (_pickerOpen)
            {
                if (keyDown)
                {
                    TakePress(vk, data.time); // the release must not reach Windows once the picker has closed
                    if (vk == VK_VOLUME_MUTE) ConfirmPicker();
                    else Signal(vk == VK_VOLUME_UP ? PickerSignal.Next : PickerSignal.Previous);
                }
                return true;
            }

            // Mute left to Windows, in every mode. (A press that just confirmed the picker may still be auto-repeating.)
            if (vk == VK_VOLUME_MUTE && WheelPress == WheelPressAction.PassThrough)
                return keyDown && IsRepeatOfTaken(vk, data.time) && !TakePress(vk, data.time);

            // Wheel press (Volume Mute) switches modes; the app picks which one. It also switches Spotify volume off.
            if (vk == VK_VOLUME_MUTE && WheelPress == WheelPressAction.CycleMode)
            {
                if (keyDown)
                {
                    _spotifyOn = false;
                    _ui.Post(_ => KnobPressed?.Invoke(), null);
                }
                return true;
            }

            // Spotify volume switched on: turning changes Spotify's volume, whatever the mode. A wheel press that
            // doesn't cycle modes is swallowed meanwhile.
            if (_spotifyOn)
            {
                if (keyDown && vk != VK_VOLUME_MUTE) Raise(vk == VK_VOLUME_UP ? DialAction.SpotifyUp : DialAction.SpotifyDown);
                return true;
            }

            // Modes where turning does one thing. The wheel press (Mute) is swallowed: it has no action of its own here.
            (DialAction Up, DialAction Down)? turn = EffectiveMode switch
            {
                DialMode.Media => (DialAction.MediaForward, DialAction.MediaBack),
                DialMode.App => (DialAction.AppUp, DialAction.AppDown),
                DialMode.Output => (DialAction.OutputNext, DialAction.OutputPrevious),
                DialMode.Mic => (DialAction.MicUp, DialAction.MicDown),
                DialMode.GrooveBox => (DialAction.GrooveUp, DialAction.GrooveDown),
                DialMode.Statsquatch => (DialAction.PanelNext, DialAction.PanelPrevious),
                _ => null,
            };
            if (turn is (var up, var down))
            {
                if (keyDown && vk != VK_VOLUME_MUTE) Raise(vk == VK_VOLUME_UP ? up : down);
                return true;
            }

            bool master = EffectiveMode == DialMode.Master
                          || (ShiftForMaster && (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0);

            if (master)
            {
                // PassThrough, or Mute in any master mode: let Windows handle it normally.
                if (MasterMethod == MasterVolumeMethod.PassThrough || vk == VK_VOLUME_MUTE)
                {
                    if (keyDown && vk != VK_VOLUME_MUTE)
                        Raise(vk == VK_VOLUME_UP ? DialAction.MasterPassedUp : DialAction.MasterPassedDown);
                    return false;
                }

                if (keyDown) Raise(vk == VK_VOLUME_UP ? DialAction.MasterUp : DialAction.MasterDown);
                return true;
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
            return true;
        }

        return false;
    }

    private static DialAction? GrooveButton(int vk) => (Keys)vk switch
    {
        Keys.MediaPreviousTrack => DialAction.PatternPrevious,
        Keys.MediaPlayPause or Keys.VolumeMute => DialAction.GrooveSwitchAxis,
        Keys.MediaNextTrack => DialAction.PatternNext,
        _ => null,
    };

    private bool CompletesChord(int chordIndex, bool sideA, uint time) =>
        _chordIndex == chordIndex && _chordSideA != sideA && unchecked(time - _chordTime) <= ChordWindowMs;

    private bool TryMatchChord(int vk, bool fromDial, out int index, out bool sideA)
    {
        uint? held = null;
        for (int i = 0; i < Chords.Count; i++)
        {
            var c = Chords[i];
            if (c.DialOnly && !fromDial) continue;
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

    private bool TryMatchBinding(int vk, bool fromDial, out ResolvedBinding match)
    {
        uint? held = null;
        foreach (var b in Bindings)
        {
            if (b.Vk != vk || (b.DialOnly && !fromDial)) continue;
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

    public void Dispose()
    {
        Uninstall();
        _hookContext?.Post(_ => Application.ExitThread(), null);
        _thread?.Join(1000);
        _thread = null;
        _hookContext = null;
    }
}
