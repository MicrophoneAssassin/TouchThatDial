using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace TouchThatDial;

/// <summary>Owns the tray icon, menu, keyboard hook, hotkey, mixer and HUD for the lifetime of the app.</summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly SynchronizationContext _ui;
    private readonly AppState _state;
    private readonly AudioMixer _mixer;
    private readonly KeyboardHook _hook;
    private readonly HotKeyWindow _hotKey;
    private readonly HudOverlay _hud;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _bypassItem;
    private readonly ToolStripMenuItem _gameSourceItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _startMenuItem;
    private readonly ToolStripMenuItem _desktopItem;
    private readonly Dictionary<DialMode, ToolStripMenuItem> _modeItems = new();
    private readonly ToolStripMenuItem _buttonsItem;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly System.Windows.Forms.Timer _learnTimeout = new() { Interval = 10_000 };
    private readonly System.Windows.Forms.Timer _pickerTimeout = new() { Interval = 5_000 }; // idle picker confirms itself
    private readonly System.Windows.Forms.Timer _outputTimer = new() { Interval = 800 }; // switch once the dial rests
    private IReadOnlyList<OutputDevice>? _outputs; // non-null while a turn is waiting to be applied
    private int _outputIndex;
    private bool _pickerActive;
    private bool _pickerStuck; // opened by a tap rather than a hold
    private int _pickerIndex;
    private int _pickerTop; // first visible row of the picker list
    private AppConfig _config;
    private Icon? _icon;
    private bool _bypassed;
    private bool _shutDown;
    private double _exactBalance; // balance with the fraction kept, for steps like 100 / 30 detents
    private SettingsForm? _settingsForm;

    public TrayApplicationContext()
    {
        _ui = SynchronizationContext.Current!;

        _config = ConfigStore.LoadConfig(out string? configError) ?? DefaultConfig();
        Ui.Start(Ui.ParseMode(_config.AppTheme));
        _state = ConfigStore.LoadState();

        _hud = new HudOverlay();
        _mixer = new AudioMixer(_config, _state.Balance);
        _mixer.MasterVolumeChanged += OnMasterVolumeChanged;

        _hook = new KeyboardHook();
        _hook.ActionRequested += OnDialAction;
        _hook.ButtonPressed += OnButtonPressed;
        _hook.HoldChanged += OnHoldChanged;
        _hook.SpotifyHoldChanged += OnSpotifyHoldChanged;
        _hook.PickerInput += OnPickerInput;
        _hook.Install();
        Log.Write($"Started. Keyboard hook installed; elevated: {Environment.IsPrivilegedProcess}");

        _learnTimeout.Tick += (_, _) => FinishLearn(null, timedOut: true);
        _pickerTimeout.Tick += (_, _) => FinishPicker();
        _outputTimer.Tick += (_, _) => ApplyOutput(announce: true);

        _hotKey = new HotKeyWindow();
        _hotKey.Pressed += ToggleBypass;

        // ---- Menu ----
        _statusItem = new ToolStripMenuItem { Enabled = false };
        var resetItem = new ToolStripMenuItem("Reset to Center", null, (_, _) => SetBalance(0));
        _bypassItem = new ToolStripMenuItem("Pause / Bypass Hook", null, (_, _) => ToggleBypass());
        var modeItem = new ToolStripMenuItem("Dial Mode");
        foreach (DialMode mode in DialModes.All)
        {
            var captured = mode;
            var item = new ToolStripMenuItem(DialModes.Name(mode), null, (_, _) => SetMode(captured, announce: true));
            _modeItems[mode] = item;
            modeItem.DropDownItems.Add(item);
        }
        _buttonsItem = new ToolStripMenuItem("Dial Buttons");
        _buttonsItem.DropDownItems.Add(new ToolStripMenuItem("(loading…)") { Enabled = false });
        _gameSourceItem = new ToolStripMenuItem("Game Source");
        _gameSourceItem.DropDownItems.Add(new ToolStripMenuItem("(loading…)") { Enabled = false });
        _startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup());
        _startMenuItem = new ToolStripMenuItem("Show in Start Menu", null, (_, _) => ToggleStartMenu());
        _desktopItem = new ToolStripMenuItem("Desktop Shortcut", null, (_, _) => ToggleDesktopShortcut());
        var settingsItem = new ToolStripMenuItem("Settings…", null, (_, _) => OpenSettings());
        var editItem = new ToolStripMenuItem("Edit Config…", null, (_, _) => OpenConfig());
        var reloadItem = new ToolStripMenuItem("Reload Config", null, (_, _) => ReloadConfig());
        var logKeysItem = new ToolStripMenuItem("Log Keys (Diagnostics)") { CheckOnClick = true };
        logKeysItem.CheckedChanged += (_, _) =>
        {
            _hook.LogKeys = logKeysItem.Checked;
            Log.Write(logKeysItem.Checked ? "--- Key logging ON ---" : "--- Key logging OFF ---");
        };
        var openLogItem = new ToolStripMenuItem("Open Log", null, (_, _) => OpenLog());
        var diagnosticsItem = new ToolStripMenuItem("Diagnostics");
        diagnosticsItem.DropDownItems.AddRange(new ToolStripItem[] { logKeysItem, openLogItem });
        var exitItem = new ToolStripMenuItem("Exit", null, (_, _) => ExitThread());

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            resetItem,
            _bypassItem,
            modeItem,
            _buttonsItem,
            _gameSourceItem,
            new ToolStripSeparator(),
            _startupItem,
            _startMenuItem,
            _desktopItem,
            settingsItem,
            editItem,
            reloadItem,
            diagnosticsItem,
            new ToolStripSeparator(),
            exitItem,
        });
        _menu.Opening += (_, _) => OnMenuOpening();
        _menu.Font = Ui.Body(9.5f);
        _menu.Opened += (_, _) => Ui.RoundCorners(_menu.Handle);
        foreach (ToolStripItem item in _menu.Items)
            if (item is ToolStripMenuItem top)
                top.DropDownOpening += (_, _) => { top.DropDown.Font = _menu.Font; top.DropDown.HandleCreated += (_, _) => Ui.RoundCorners(top.DropDown.Handle); if (top.DropDown.IsHandleCreated) Ui.RoundCorners(top.DropDown.Handle); };

        _tray = new NotifyIcon { ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowBalanceHud(force: true);
        };

        ApplySettings(showHotkeyErrors: true);

        _pollTimer = new System.Windows.Forms.Timer { Interval = _config.SessionRefreshMs };
        _pollTimer.Tick += (_, _) => SafePoll();
        _pollTimer.Start();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += OnSessionEnding;
        StartupRegistration.RefreshPathIfEnabled();
        StartMenuShortcut.RefreshPathIfEnabled();
        StartMenuShortcut.EnsureOnce();

        if (configError is not null)
            Notify($"config.json could not be read, using defaults.\n{configError}", ToolTipIcon.Warning);
        else if (ConfigStore.IsFirstRun)
            _ui.Post(_ => AskForDevice(), null); // once the message loop is running
    }

    private TaskDialogPage? _devicePage;

    /// <summary>First run: asks what sends the volume keys. Closing it keeps the defaults (the knob choice).</summary>
    private void AskForDevice()
    {
        if (_shutDown) return;
        var knob = new TaskDialogCommandLinkButton("A volume knob or dial", "Pressing the knob switches what it controls.");
        var keys = new TaskDialogCommandLinkButton("Volume keys on a keyboard", "The Mute key keeps muting Windows. Scroll Lock switches modes.");
        var d100h = new TaskDialogCommandLinkButton("A Ulanzi D100H", "Like a knob, and also sets up its side buttons.");
        _devicePage = new TaskDialogPage
        {
            Caption = "Touch That Dial",
            Heading = "What will you use to control the volume?",
            Text = "Your volume keys now balance game and chat audio. You can change this later in Settings.",
            AllowCancel = true,
            Buttons = { knob, keys, d100h },
            DefaultButton = knob,
        };
        var choice = TaskDialog.ShowDialog(_devicePage, TaskDialogStartupLocation.CenterScreen);
        _devicePage = null;
        if (_shutDown) return;
        if (choice == keys) UpdateConfigOnDisk(config => config.ApplyKeyboardPreset());
        else if (choice == d100h) UpdateConfigOnDisk(config => config.ApplyD100HPreset());
    }

    private static AppConfig DefaultConfig()
    {
        var config = new AppConfig();
        config.Normalize();
        return config;
    }

    // ---- Dial -------------------------------------------------------------------

    private void OnDialAction(DialAction action)
    {
        if (_shutDown || _bypassed) return;
        double step = _config.InvertDirection ? -_config.StepSize : _config.StepSize;

        switch (action)
        {
            case DialAction.TowardGame:
            case DialAction.TowardChat:
                // Keep the fraction between detents, unless the balance was changed some other way.
                if (RoundBalance(_exactBalance) != _mixer.Balance) _exactBalance = _mixer.Balance;
                _exactBalance = Math.Clamp(_exactBalance + (action == DialAction.TowardChat ? step : -step), ChatMix.Min, ChatMix.Max);
                SetBalance(RoundBalance(_exactBalance));
                break;
            case DialAction.Reset:
                SetBalance(0);
                break;
            case DialAction.MasterUp:
            case DialAction.MasterDown:
                int delta = action == DialAction.MasterUp ? _config.MasterVolumeStep : -_config.MasterVolumeStep;
                int level = _mixer.AdjustMaster(delta);
                UpdateIndicators();
                if (level >= 0 && _config.ShowHud)
                    _hud.ShowMessage("MASTER VOLUME", $"{level}%", MasterAccent);
                break;
            case DialAction.MediaForward:
            case DialAction.MediaBack:
                bool fwd = (action == DialAction.MediaForward) != _config.InvertDirection;
                string seek = MediaScrub.Seek(fwd);
                if (_config.ShowHud) _hud.ShowMessage("SCRUB", seek, MediaAccent);
                break;
            case DialAction.AppUp:
            case DialAction.AppDown:
                int appDelta = action == DialAction.AppUp ? _config.MasterVolumeStep : -_config.MasterVolumeStep;
                AppVolumeResult? app = null;
                try { app = _mixer.AdjustForegroundApp(appDelta); }
                catch (Exception ex) { Log.Write("App volume change failed", ex); }
                _appLevel = app?.Level ?? -1;
                UpdateIndicators();
                if (!_config.ShowHud) break;
                if (app is null) _hud.ShowMessage("APP VOLUME", "No foreground app", AlertAccent);
                else if (app.Value.Level < 0) _hud.ShowMessage("APP VOLUME", $"{app.Value.App} isn't playing audio", AlertAccent);
                else _hud.ShowMessage("APP VOLUME", $"{app.Value.App}  ·  {app.Value.Level}%", AppAccent);
                break;
            case DialAction.SpotifyUp:
            case DialAction.SpotifyDown:
                int spDelta = action == DialAction.SpotifyUp ? _config.MasterVolumeStep : -_config.MasterVolumeStep;
                IReadOnlyList<AppVolumeResult> media = Array.Empty<AppVolumeResult>();
                try { media = _mixer.AdjustMediaApps(spDelta); }
                catch (Exception ex) { Log.Write("Spotify / YouTube volume change failed", ex); }
                if (!_config.ShowHud) break;
                if (media.Count == 0) _hud.ShowMessage("SPOTIFY / YOUTUBE", "Nothing is playing audio", AlertAccent);
                else _hud.ShowMessage("SPOTIFY / YOUTUBE", string.Join("  ·  ", media.Select(m => $"{m.App} {m.Level}%")), AppAccent);
                break;
            case DialAction.OutputNext:
            case DialAction.OutputPrevious:
                StepOutput(action == DialAction.OutputNext ? 1 : -1);
                break;
            case DialAction.MicUp:
            case DialAction.MicDown:
                int micDelta = action == DialAction.MicUp ? _config.MasterVolumeStep : -_config.MasterVolumeStep;
                _micLevel = _mixer.AdjustMic(micDelta);
                UpdateIndicators();
                if (_micLevel >= 0 && _config.ShowHud)
                    _hud.ShowMessage("MIC VOLUME", $"{_micLevel}%", MicAccent);
                else if (_micLevel < 0)
                    _hud.ShowMessage("MIC VOLUME", "No microphone found", AlertAccent);
                break;
        }
    }

    private static int RoundBalance(double balance) => (int)Math.Round(balance, MidpointRounding.AwayFromZero);

    private void SetBalance(int balance)
    {
        try
        {
            _mixer.SetBalance(balance);
        }
        catch (Exception ex)
        {
            Log.Write("Applying balance failed", ex);
        }
        _state.Balance = _mixer.Balance;
        UpdateIndicators();
        ShowBalanceHud(force: false);
    }

    private void ShowBalanceHud(bool force)
    {
        if (_config.ShowHud || force) _hud.ShowBalance(_mixer.Balance);
    }

    // ---- Modes & dial buttons ------------------------------------------------------

    private int _micLevel = -1;
    private int _appLevel = -1; // last level the dial set in App Volume mode; -1 = unknown
    private static Color MediaAccent => HudOverlay.GameAccent;
    private static Color MicAccent => HudOverlay.ChatAccent;
    private static Color MasterAccent => HudOverlay.Theme.MasterAccent;
    private static Color AppAccent => HudOverlay.Theme.AppAccent;
    private static Color OutputAccent => HudOverlay.Theme.ActiveAccent;
    private static Color AlertAccent => HudOverlay.Theme.AlertAccent;

    private void OnButtonPressed(ButtonAction action)
    {
        if (_shutDown) return;
        switch (action)
        {
            case ButtonAction.CycleMode:
            case ButtonAction.ToggleMode:
                CycleToNextMode();
                break;
            case ButtonAction.ChatMixMode:
                SetMode(DialMode.ChatMix, announce: true);
                break;
            case ButtonAction.MasterMode:
                SetMode(DialMode.Master, announce: true);
                break;
            case ButtonAction.TogglePause:
                ToggleBypass();
                break;
            case ButtonAction.ResetBalance:
                if (!_bypassed) SetBalance(0);
                break;
        }
    }

    private void OnSpotifyHoldChanged(bool held)
    {
        if (_shutDown || !_config.ShowHud) return;
        if (held) _hud.ShowMessage("SPOTIFY / YOUTUBE ON", "Dial controls Spotify + YouTube  ·  click again to go back", AppAccent);
        else _hud.ShowMessage("SPOTIFY / YOUTUBE OFF", "Dial back to normal", AppAccent);
    }

    private void OnHoldChanged(bool held)
    {
        if (_shutDown) return;
        UpdateIndicators();
        if (held) AnnounceMode(DialMode.Master, holding: true);
        else if (_hook.Mode == DialMode.ChatMix) ShowBalanceHud(force: false);
    }

    // ---- Audio Output mode --------------------------------------------------------------

    /// <summary>Highlights the next / previous output. Windows only switches once the dial rests, so passing over a device doesn't select it.</summary>
    private void StepOutput(int direction)
    {
        _outputTimer.Stop();
        if (_outputs is null)
        {
            try { (_outputs, _outputIndex) = OutputSwitcher.List(); }
            catch (Exception ex) { Log.Write("Listing output devices failed", ex); }
        }
        if (_outputs is null || _outputs.Count == 0)
        {
            _outputs = null;
            _hud.ShowMessage("AUDIO OUTPUT", "No output device found", AlertAccent);
            return;
        }

        int count = _outputs.Count;
        _outputIndex = _outputIndex < 0 ? 0 : (_outputIndex + direction + count) % count;
        int top = Math.Clamp(_outputIndex - HudOverlay.PickerVisibleRows / 2, 0, Math.Max(0, count - HudOverlay.PickerVisibleRows));
        _hud.ShowList("AUDIO OUTPUT", _outputs.Select(d => d.Name).ToList(), _outputIndex, top, OutputAccent);
        _outputTimer.Start();
    }

    /// <summary>Switches Windows to the highlighted output (a no-op if none is waiting).</summary>
    private void ApplyOutput(bool announce)
    {
        _outputTimer.Stop();
        if (_outputs is null) return;
        var device = _outputs[_outputIndex];
        _outputs = null;
        try
        {
            OutputSwitcher.SetDefault(device.Id);
        }
        catch (Exception ex)
        {
            Log.Write($"Switching output to {device.Name} failed", ex);
            _hud.ShowMessage("AUDIO OUTPUT", $"Couldn't switch to {device.Name}", AlertAccent);
            return;
        }
        SafePoll(); // give apps on the new device the ChatMix blend right away
        UpdateIndicators();
        if (announce && _config.ShowHud) _hud.ShowMessage("AUDIO OUTPUT", device.Name, OutputAccent);
    }

    // ---- Mode picker (hold a ModePicker button and turn the dial) ------------------------

    private void OnPickerInput(PickerSignal signal)
    {
        if (_shutDown) return;
        var order = PickerOrder;
        switch (signal)
        {
            case PickerSignal.Open:
                ApplyOutput(announce: false); // don't let its message cover the picker
                _pickerActive = true;
                _pickerStuck = false;
                _pickerIndex = order.ToList().IndexOf(_hook.Mode); // -1 (no highlight) if the current mode isn't listed
                _pickerTop = 0;
                RestartPickerTimeout();
                ShowPicker();
                break;
            case PickerSignal.Next:
            case PickerSignal.Previous:
                if (!_pickerActive) return;
                _pickerIndex = signal == PickerSignal.Next ? (_pickerIndex + 1) % order.Count
                    : _pickerIndex <= 0 ? order.Count - 1 : _pickerIndex - 1;
                RestartPickerTimeout();
                ShowPicker();
                break;
            case PickerSignal.Stuck:
                if (!_pickerActive) return;
                _pickerStuck = true;
                RestartPickerTimeout();
                ShowPicker();
                break;
            case PickerSignal.Confirm:
                FinishPicker();
                break;
        }
    }

    private void RestartPickerTimeout()
    {
        _pickerTimeout.Stop();
        _pickerTimeout.Start();
    }

    private void ShowPicker()
    {
        var order = PickerOrder;
        int rows = Math.Min(order.Count, HudOverlay.PickerVisibleRows);
        if (_pickerIndex < _pickerTop) _pickerTop = _pickerIndex;
        else if (_pickerIndex >= _pickerTop + rows) _pickerTop = _pickerIndex - rows + 1;
        _pickerTop = Math.Clamp(_pickerTop, 0, order.Count - rows);

        var names = order.Select(DialModes.Name).ToList();
        string title = _pickerStuck ? "PICK DIAL MODE  ·  tap again to confirm" : "PICK DIAL MODE  ·  release to confirm";
        _hud.ShowList(title, names, _pickerIndex, _pickerTop, MasterAccent, holdMs: 6_000);
    }

    /// <summary>Applies the highlighted mode and closes the picker (a no-op if it is already closed).</summary>
    private void FinishPicker()
    {
        _pickerTimeout.Stop();
        if (!_pickerActive) return;
        _pickerActive = false;
        _hook.ClosePicker();
        var order = PickerOrder;
        // Nothing highlighted: the current mode isn't listed and the dial wasn't turned, so stay in it.
        SetMode(_pickerIndex < 0 ? _hook.Mode : order[Math.Min(_pickerIndex, order.Count - 1)], announce: true);
    }

    private void CancelPicker()
    {
        _pickerTimeout.Stop();
        _pickerActive = false;
        _hook.ClosePicker();
    }

    private IReadOnlyList<DialMode> PickerOrder => _config.PickerModes is { Count: > 0 } list ? list : DialModes.All;

    private IReadOnlyList<DialMode> CycleOrder => _config.CycleModes is { Count: > 0 } list ? list : DialModes.All;

    private void CycleToNextMode()
    {
        var order = CycleOrder;
        int index = -1;
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i] == _hook.Mode) { index = i; break; }
        }
        // Not in the cycle (e.g. picked from the menu) → start at the first mode in the cycle.
        SetMode(order[(index + 1) % order.Count], announce: true);
    }

    private void SetMode(DialMode mode, bool announce)
    {
        if (mode == DialMode.App) _appLevel = -1; // a different app may be in front by now
        ApplyOutput(announce: false); // leaving Audio Output mode keeps the highlighted device
        _hook.Mode = mode;
        UpdateIndicators();
        if (announce) AnnounceMode(mode, holding: false);
    }

    private void AnnounceMode(DialMode mode, bool holding)
    {
        if (!_config.ShowHud) return;
        if (mode == DialMode.ChatMix)
        {
            ShowBalanceHud(force: false);
            return;
        }
        if (mode == DialMode.Media)
        {
            _hud.ShowMessage("MEDIA SCRUB MODE", $"Dial seeks the foreground player{CyclePosition(mode)}", MediaAccent);
            return;
        }
        if (mode == DialMode.App)
        {
            _hud.ShowMessage("APP VOLUME MODE", $"Dial controls the foreground app's volume{CyclePosition(mode)}", AppAccent);
            return;
        }
        if (mode == DialMode.Output)
        {
            string output = OutputSwitcher.CurrentName() ?? "no output device";
            _hud.ShowMessage("AUDIO OUTPUT MODE", $"{output}{CyclePosition(mode)}", OutputAccent);
            return;
        }
        if (mode == DialMode.Mic)
        {
            _micLevel = _mixer.GetMicLevel();
            string level = _micLevel >= 0 ? $"{_micLevel}%" : "no microphone found";
            _hud.ShowMessage("MIC VOLUME MODE", $"Dial controls the microphone ({level}){CyclePosition(mode)}", MicAccent);
            return;
        }
        string how = _config.MasterVolumeMethod == MasterVolumeMethod.Direct ? "this app" : "Windows";
        string position = CyclePosition(mode);
        string detail = holding ? "Release the button to go back to ChatMix" : $"Dial controls master volume ({how}){position}";
        _hud.ShowMessage("MASTER VOLUME MODE", detail, MasterAccent);
    }

    /// <summary>"  ·  mode 2 of 3" when the mode is part of a cycle of more than one mode.</summary>
    private string CyclePosition(DialMode mode)
    {
        var order = CycleOrder;
        int index = -1;
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i] == mode) { index = i; break; }
        }
        return index >= 0 && order.Count > 1 ? $"  ·  mode {index + 1} of {order.Count}" : "";
    }

    private void RebuildButtonsMenu()
    {
        foreach (ToolStripItem old in _buttonsItem.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        _buttonsItem.DropDownItems.Clear();

        if (_config.ButtonBindings.Count == 0 && _config.ChordBindings.Count == 0)
        {
            _buttonsItem.DropDownItems.Add(new ToolStripMenuItem("(no buttons assigned)") { Enabled = false });
        }
        else
        {
            foreach (var binding in _config.ButtonBindings)
            {
                string source = binding.DialOnly ? " (dial only)" : " (KEYBOARD TOO)";
                _buttonsItem.DropDownItems.Add(new ToolStripMenuItem($"{binding.Key}{source}  →  {ButtonBinding.Describe(binding.Action)}") { Enabled = false });
            }
            foreach (var chord in _config.ChordBindings)
            {
                string source = chord.DialOnly ? " (dial only)" : " (KEYBOARD TOO)";
                _buttonsItem.DropDownItems.Add(new ToolStripMenuItem($"{chord.KeyA} + {chord.KeyB}{source}  →  {ButtonBinding.Describe(chord.Action)}") { Enabled = false });
            }
        }

        _buttonsItem.DropDownItems.Add(new ToolStripSeparator());
        foreach (ButtonAction action in Enum.GetValues<ButtonAction>())
        {
            if (action == ButtonAction.ToggleMode) continue; // legacy alias of CycleMode
            var captured = action;
            _buttonsItem.DropDownItems.Add(new ToolStripMenuItem($"Assign: {ButtonBinding.Describe(action)}…", null,
                (_, _) => BeginLearn(captured)));
        }
        _buttonsItem.DropDownItems.Add(new ToolStripMenuItem("Assign: Reset to Center (2 buttons)…", null,
            (_, _) => BeginLearn(ButtonAction.ResetBalance, chord: true)));
        _buttonsItem.DropDownItems.Add(new ToolStripSeparator());
        _buttonsItem.DropDownItems.Add(new ToolStripMenuItem("Use Ulanzi D100H Preset (replaces all)", null, (_, _) => ApplyD100HPreset()));
        _buttonsItem.DropDownItems.Add(new ToolStripMenuItem("Clear All Assignments", null, (_, _) => ClearBindings())
        {
            Enabled = _config.ButtonBindings.Count > 0 || _config.ChordBindings.Count > 0,
        });
    }

    private ButtonAction _learnAction;
    private bool _learnChord;
    private string? _chordFirst;
    private bool _chordFirstDialOnly;

    private void BeginLearn(ButtonAction action, bool chord = false)
    {
        _learnAction = action;
        _learnChord = chord;
        _chordFirst = null;
        StartLearnPrompt(chord ? "PRESS THE FIRST BUTTON" : "PRESS A KEY OR BUTTON",
            $"Assigning: {ButtonBinding.Describe(action)}{(chord ? " (2 buttons)" : "")}  ·  Esc to cancel");
    }

    private void StartLearnPrompt(string title, string detail)
    {
        _hook.BeginLearn((spec, injected) => FinishLearn(spec, timedOut: false, dialOnly: injected));
        _learnTimeout.Stop();
        _learnTimeout.Start();
        _hud.ShowMessage(title, detail, HudOverlay.Theme.Neutral, holdMs: 10_000);
    }

    private void FinishLearn(string? spec, bool timedOut, bool dialOnly = false)
    {
        _learnTimeout.Stop();
        _hook.CancelLearn();

        if (spec is null)
        {
            _chordFirst = null;
            _hud.ShowMessage(timedOut ? "NO BUTTON DETECTED" : "CANCELLED",
                timedOut ? "It may not send a key Windows can see" : "No button was assigned",
                AlertAccent);
            return;
        }

        if (!dialOnly && string.Equals(spec, _config.BypassHotkey, StringComparison.OrdinalIgnoreCase))
        {
            _hud.ShowMessage("ALREADY IN USE", $"{spec} is the Pause / Bypass hotkey", AlertAccent);
            return;
        }

        // Not recognized as coming from a dial, so it may be the keyboard. Binding Ctrl/Alt/Win+key would swallow that
        // shortcut in every app (e.g. Ctrl+V), so refuse it.
        if (!dialOnly && KeySpec.TryParse(spec, out uint learnedMods, out _)
            && (learnedMods & (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_WIN)) != 0)
        {
            _chordFirst = null;
            _hud.ShowMessage("KEYBOARD SHORTCUT", $"Assigning {spec} would break it everywhere  ·  D100H? Use its preset first", AlertAccent);
            return;
        }

        if (_learnChord)
        {
            if (_chordFirst is null)
            {
                _chordFirst = spec;
                _chordFirstDialOnly = dialOnly;
                StartLearnPrompt("NOW PRESS THE SECOND BUTTON", $"First: {spec}  ·  Esc to cancel");
                return;
            }
            if (string.Equals(spec, _chordFirst, StringComparison.OrdinalIgnoreCase))
            {
                _chordFirst = null;
                _hud.ShowMessage("PICK TWO DIFFERENT BUTTONS", "Both presses were the same button", AlertAccent);
                return;
            }

            string keyA = _chordFirst;
            bool chordDialOnly = _chordFirstDialOnly && dialOnly;
            _chordFirst = null;
            UpdateConfigOnDisk(config =>
            {
                config.ChordBindings.RemoveAll(c => c.Action == _learnAction);
                config.ChordBindings.Add(new ChordBinding { KeyA = keyA, KeyB = spec, Action = _learnAction, DialOnly = chordDialOnly });
            });
            _hud.ShowMessage("2-BUTTON COMBO ASSIGNED", $"{keyA} + {spec}  →  {ButtonBinding.Describe(_learnAction)}", MasterAccent);
            return;
        }

        UpdateConfigOnDisk(config =>
        {
            config.ButtonBindings.RemoveAll(b => b.DialOnly == dialOnly && string.Equals(b.Key, spec, StringComparison.OrdinalIgnoreCase));
            config.ButtonBindings.Add(new ButtonBinding { Key = spec, Action = _learnAction, DialOnly = dialOnly });
        });
        string where = dialOnly ? "  (dial only — your keyboard is unaffected)" : "";
        _hud.ShowMessage("BUTTON ASSIGNED", $"{spec}  →  {ButtonBinding.Describe(_learnAction)}{where}", MasterAccent);
    }

    private void ClearBindings()
    {
        UpdateConfigOnDisk(config =>
        {
            config.ButtonBindings.Clear();
            config.ChordBindings.Clear();
        });
        if (_hook.Mode != DialMode.ChatMix) SetMode(DialMode.ChatMix, announce: true);
    }

    /// <summary>Assigns the D100H's side buttons (Ctrl+Y = Mode Picker, Ctrl+V = Reset), replacing everything else.</summary>
    private void ApplyD100HPreset()
    {
        UpdateConfigOnDisk(config => config.ApplyD100HPreset());
        string list = string.Join(",  ", _config.ButtonBindings.Select(b => $"{b.Key} → {ButtonBinding.Describe(b.Action)}"));
        _hud.ShowMessage("D100H PRESET APPLIED", list, MasterAccent);
    }

    /// <summary>Re-reads config.json (so hand edits are kept), changes it, saves it and applies it.</summary>
    private void UpdateConfigOnDisk(Action<AppConfig> change)
    {
        var config = ConfigStore.LoadConfig(out _) ?? _config;
        change(config);
        config.Normalize();
        try
        {
            ConfigStore.SaveConfig(config);
        }
        catch (Exception ex)
        {
            Log.Write("Saving config failed", ex);
            Notify($"Could not save config.json: {ex.Message}", ToolTipIcon.Warning);
        }
        _config = config;
        ApplySettings(showHotkeyErrors: false);
    }

    // ---- Bypass ---------------------------------------------------------------------

    private void ToggleBypass()
    {
        CancelPicker();
        ApplyOutput(announce: false);
        _bypassed = !_bypassed;
        _hook.Bypassed = _bypassed;
        UpdateIndicators();

        string hotkey = string.IsNullOrWhiteSpace(_config.BypassHotkey) ? "the tray menu" : _config.BypassHotkey;
        if (_bypassed)
            _hud.ShowMessage("CHATMIX PAUSED", $"Volume keys control Windows  ·  {hotkey} to resume", AlertAccent);
        else
            _hud.ShowMessage("CHATMIX ACTIVE", $"Dial controls Game / Chat  ·  {ChatMix.Describe(_mixer.Balance)}", HudOverlay.Theme.ActiveAccent);
    }

    // ---- Menu ---------------------------------------------------------------------

    private void OnMenuOpening()
    {
        SafePoll();
        UpdateIndicators();
        try { _startupItem.Checked = StartupRegistration.IsEnabled(); }
        catch (Exception ex) { Log.Write("Reading startup entry failed", ex); }
        try { _startMenuItem.Checked = StartMenuShortcut.Exists(); }
        catch (Exception ex) { Log.Write("Reading Start menu shortcut failed", ex); }
        try { _desktopItem.Checked = StartMenuShortcut.DesktopExists(); }
        catch (Exception ex) { Log.Write("Reading desktop shortcut failed", ex); }
        RebuildGameSourceMenu();
        RebuildButtonsMenu();
    }

    private void RebuildGameSourceMenu()
    {
        foreach (ToolStripItem old in _gameSourceItem.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        _gameSourceItem.DropDownItems.Clear();

        string? selected = _config.GameProcess;
        var auto = new ToolStripMenuItem("All Other Apps (Auto)", null, (_, _) => SetGameSource(null))
        {
            Checked = selected is null,
        };
        _gameSourceItem.DropDownItems.Add(auto);
        _gameSourceItem.DropDownItems.Add(new ToolStripSeparator());

        var names = _mixer.GetGameSourceCandidates().ToList();
        if (selected is not null && !ProcessNames.Contains(names, selected))
            names.Insert(0, selected);

        if (names.Count == 0)
            _gameSourceItem.DropDownItems.Add(new ToolStripMenuItem("(no other apps playing audio)") { Enabled = false });

        foreach (string name in names)
        {
            bool isSelected = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase);
            bool running = ProcessNames.Contains(_mixer.GetGameSourceCandidates(), name);
            string captured = name;
            _gameSourceItem.DropDownItems.Add(new ToolStripMenuItem(running ? name : $"{name} (not running)", null,
                (_, _) => SetGameSource(captured)) { Checked = isSelected });
        }
    }

    private void SetGameSource(string? processName)
    {
        UpdateConfigOnDisk(config => config.GameProcess = processName);
        ShowBalanceHud(force: false);
    }

    private void ToggleStartup()
    {
        try
        {
            bool enable = !StartupRegistration.IsEnabled();
            StartupRegistration.SetEnabled(enable);
            _startupItem.Checked = enable;
        }
        catch (Exception ex)
        {
            Log.Write("Changing startup entry failed", ex);
            Notify($"Could not change the startup setting: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private void ToggleStartMenu()
    {
        try
        {
            bool enable = !StartMenuShortcut.Exists();
            StartMenuShortcut.SetEnabled(enable);
            _startMenuItem.Checked = enable;
        }
        catch (Exception ex)
        {
            Log.Write("Changing Start menu shortcut failed", ex);
            Notify($"Could not change the Start menu shortcut: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private void ToggleDesktopShortcut()
    {
        try
        {
            bool enable = !StartMenuShortcut.DesktopExists();
            StartMenuShortcut.SetDesktopEnabled(enable);
            _desktopItem.Checked = enable;
        }
        catch (Exception ex)
        {
            Log.Write("Changing desktop shortcut failed", ex);
            Notify($"Could not change the desktop shortcut: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        CancelPicker();
        _settingsForm = new SettingsForm(_config, _hook, result =>
        {
            UpdateConfigOnDisk(config =>
            {
                // null = the theme's own color, stored as the app default so later theme changes follow it.
                config.GameColor = result.GameColor is Color game ? ColorText.Format(game) : AppConfig.DefaultGameColor;
                config.ChatColor = result.ChatColor is Color chat ? ColorText.Format(chat) : AppConfig.DefaultChatColor;
                config.DetentsToFull = result.DetentsToFull;
                config.Theme = result.Theme.Name;
                config.Shape = result.Shape.ToString();
                config.HudOpacity = result.Opacity;
                config.AppTheme = result.AppTheme.ToString();
                config.CycleModes = result.CycleModes;
                config.PickerModes = result.PickerModes;
                config.ButtonBindings = result.Buttons;
                config.ChordBindings = result.Chords;
                config.WheelPress = result.WheelPress;
                config.DialShortcutMaxGapMs = result.ShortcutGapMs;
            });
            // A mode just taken out of the switcher shouldn't stay active with no way to cycle back to it.
            if (!CycleOrder.Contains(_hook.Mode)) SetMode(CycleOrder[0], announce: true);
            else ShowBalanceHud(force: true);
        },
        preview: (theme, game, chat) =>
        {
            // Unsaved choices show on the tray icon right away; closing the window puts the saved ones back.
            SetTheme(theme, game, chat);
            UpdateIndicators();
        });
        _settingsForm.FormClosed += (_, _) =>
        {
            _settingsForm = null;
            ApplyThemeFromConfig();
            UpdateIndicators();
        };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void OpenConfig()
    {
        if (!File.Exists(ConfigStore.ConfigPath))
            ConfigStore.SaveConfig(_config);
        try
        {
            Process.Start(new ProcessStartInfo(ConfigStore.ConfigPath) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // No app associated with .json: fall back to Notepad.
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{ConfigStore.ConfigPath}\"") { UseShellExecute = true });
        }
    }

    private void OpenLog()
    {
        string path = Path.Combine(ConfigStore.Folder, "log.txt");
        if (!File.Exists(path)) Log.Write("Log opened");
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private void ReloadConfig()
    {
        var config = ConfigStore.LoadConfig(out string? error);
        if (config is null)
        {
            Notify($"config.json has an error, keeping the current settings.\n{error}", ToolTipIcon.Warning);
            return;
        }
        _config = config;
        if (ApplySettings(showHotkeyErrors: true))
            Notify("Config reloaded.", ToolTipIcon.Info);
    }

    /// <summary>Pushes the current config into every component. Returns false if something needed a warning.</summary>
    private bool ApplySettings(bool showHotkeyErrors)
    {
        _hook.MasterMethod = _config.MasterVolumeMethod;
        _hook.ShiftForMaster = _config.ShiftForMasterVolume;
        _hook.WheelPress = _config.WheelPress;

        var resolved = new List<ResolvedBinding>();
        var invalid = new List<string>();
        foreach (var b in _config.ButtonBindings)
        {
            if (KeySpec.TryParse(b.Key, out uint mods, out Keys key) && !KeySpec.IsVolumeKey((int)key) && !KeySpec.IsModifierKey((int)key))
                resolved.Add(new ResolvedBinding((int)key, mods, b.Action, b.DialOnly, b.Key));
            else
                invalid.Add(b.Key);
        }
        _hook.Bindings = resolved;

        var chords = new List<ResolvedChord>();
        foreach (var c in _config.ChordBindings)
        {
            bool oneShot = c.Action is ButtonAction.CycleMode or ButtonAction.ToggleMode or ButtonAction.ChatMixMode
                or ButtonAction.MasterMode or ButtonAction.TogglePause or ButtonAction.ResetBalance;
            if (oneShot
                && KeySpec.TryParse(c.KeyA, out uint modsA, out Keys keyA) && !KeySpec.IsVolumeKey((int)keyA) && !KeySpec.IsModifierKey((int)keyA)
                && KeySpec.TryParse(c.KeyB, out uint modsB, out Keys keyB) && !KeySpec.IsVolumeKey((int)keyB) && !KeySpec.IsModifierKey((int)keyB))
                chords.Add(new ResolvedChord((int)keyA, modsA, (int)keyB, modsB, c.Action, c.DialOnly));
            else
                invalid.Add($"{c.KeyA} + {c.KeyB}");
        }
        _hook.Chords = chords;
        Log.Write($"Bindings: [{string.Join(", ", resolved.Select(b => $"{b.Spec}{(b.DialOnly ? "/dial" : "/ANY")}->{b.Action}"))}]  " +
                  $"Chords: [{string.Join(", ", _config.ChordBindings.Select(c => $"{c.KeyA}+{c.KeyB}{(c.DialOnly ? "/dial" : "/ANY")}"))}]");
        _hook.ChordWindowMs = (uint)_config.ChordWindowMs;
        _hook.DialShortcutMaxGapMs = (uint)_config.DialShortcutMaxGapMs;
        if (invalid.Count > 0 && showHotkeyErrors)
            Notify($"Ignoring invalid button key(s): {string.Join(", ", invalid)}", ToolTipIcon.Warning);

        ApplyThemeFromConfig();
        _hud.HoldMs = _config.HudTimeoutMs;
        _hud.FadeMs = _config.HudFadeMs;
        _hud.BottomOffset = _config.HudBottomOffset;

        try
        {
            _mixer.UpdateConfig(_config);
        }
        catch (Exception ex)
        {
            Log.Write("Applying config to the mixer failed", ex);
        }

        if (_pollTimer is not null) _pollTimer.Interval = _config.SessionRefreshMs;

        bool ok = _hotKey.Register(_config.BypassHotkey, out string? hotkeyError);
        _bypassItem.ShortcutKeyDisplayString = ok && !string.IsNullOrWhiteSpace(_config.BypassHotkey) ? _config.BypassHotkey : null;
        if (!ok && showHotkeyErrors)
            Notify($"Bypass hotkey not registered: {hotkeyError}", ToolTipIcon.Warning);

        UpdateIndicators();
        return ok;
    }

    private void ApplyThemeFromConfig()
    {
        Ui.SetMode(Ui.ParseMode(_config.AppTheme));
        var theme = HudTheme.Find(_config.Theme).WithShape(HudShapes.Parse(_config.Shape)).WithOpacity(_config.HudOpacity);
        SetTheme(theme, theme.Game(_config.GameColor), theme.Chat(_config.ChatColor));
    }

    private static void SetTheme(HudTheme theme, Color game, Color chat)
    {
        HudOverlay.Theme = theme;
        HudOverlay.GameAccent = game;
        HudOverlay.ChatAccent = chat;
        HudOverlay.TrayGame = game == theme.DefaultGame ? HudTheme.Dark.DefaultGame : game;
        HudOverlay.TrayChat = chat == theme.DefaultChat ? HudTheme.Dark.DefaultChat : chat;
    }

    // ---- Status ---------------------------------------------------------------------

    private void UpdateIndicators()
    {
        string balance = ChatMix.Describe(_mixer.Balance);
        bool master = _hook.EffectiveMode == DialMode.Master;
        bool mic = _hook.EffectiveMode == DialMode.Mic;
        bool media = _hook.EffectiveMode == DialMode.Media;
        bool appMode = _hook.EffectiveMode == DialMode.App;
        bool output = _hook.EffectiveMode == DialMode.Output;
        string outputName = output ? OutputSwitcher.CurrentName() ?? "none" : "";
        if (mic && _micLevel < 0) _micLevel = _mixer.GetMicLevel();
        _statusItem.Text = _bypassed ? $"Balance: {balance} — PAUSED"
            : media ? "Media Scrub mode"
            : appMode ? "App Volume mode"
            : output ? $"Output: {outputName.Replace("&", "&&")} — Audio Output mode"
            : mic ? $"Mic volume: {(_micLevel >= 0 ? _micLevel + "%" : "n/a")} — Mic Volume mode"
            : master ? $"Balance: {balance} — Master Volume mode"
            : $"Balance: {balance}";
        _bypassItem.Checked = _bypassed;
        foreach (var (mode, item) in _modeItems) item.Checked = _hook.Mode == mode;

        var (gameCount, chatCount) = _mixer.BucketCounts();
        string source = _config.GameProcess ?? "Auto";
        string tip = _bypassed
            ? $"Touch That Dial — paused\n{balance}"
            : media ? "Touch That Dial — Media Scrub mode"
            : appMode ? "Touch That Dial — App Volume mode"
            : output ? $"Touch That Dial — Audio Output mode\n{outputName}"
            : mic ? $"Touch That Dial — Mic Volume mode\n{(_micLevel >= 0 ? _micLevel + "%" : "n/a")}"
            : master ? $"Touch That Dial — Master Volume mode\n{balance}"
            : $"Touch That Dial\n{balance}\nGame: {source} ({gameCount}) · Chat: {chatCount}";
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;

        var old = _icon;
        int volumeLevel = master ? _mixer.GetMasterLevel() : appMode ? _appLevel : -1;
        _icon = TrayIconRenderer.Create(_mixer.Balance, _bypassed, master, mic ? _micLevel : -1, media, appMode, volumeLevel, output);
        _tray.Icon = _icon;
        old?.Dispose();
    }

    private int _masterRedrawQueued; // 1 while a redraw is posted, so a burst of notifications draws once

    /// <summary>
    /// Master volume moved (COM thread). In pass-through mode Windows handles the dial's keys itself,
    /// so this is the only way the tray pointer learns the new level.
    /// </summary>
    private void OnMasterVolumeChanged()
    {
        if (Interlocked.Exchange(ref _masterRedrawQueued, 1) == 1) return;
        _ui.Post(_ =>
        {
            Interlocked.Exchange(ref _masterRedrawQueued, 0);
            if (_shutDown || _hook.EffectiveMode != DialMode.Master) return;
            UpdateIndicators();
        }, null);
    }

    private void Notify(string text, ToolTipIcon icon) => _tray.ShowBalloonTip(4000, "Touch That Dial", text, icon);

    private void SafePoll()
    {
        if (_shutDown) return;
        try
        {
            _mixer.Poll();
        }
        catch (Exception ex)
        {
            Log.Write("Session refresh failed", ex);
        }
    }

    // ---- System events ------------------------------------------------------------------

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        _ui.Post(_ =>
        {
            if (_shutDown) return;
            try
            {
                _hook.Reinstall(); // Windows can drop low-level hooks across sleep
            }
            catch (Exception ex)
            {
                Log.Write("Re-installing the keyboard hook failed", ex);
            }
            SafePoll();
        }, null);
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => _ui.Send(_ => Shutdown(), null);

    // ---- Shutdown -----------------------------------------------------------------------

    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        _pollTimer.Stop();
        _learnTimeout.Stop();
        _outputTimer.Stop();

        _devicePage?.BoundDialog?.Close();
        _settingsForm?.Close();
        _hook.Dispose();   // UnhookWindowsHookEx
        _hotKey.Dispose(); // UnregisterHotKey

        ConfigStore.SaveState(_state);
        if (_config.RestoreVolumesOnExit)
        {
            try { _mixer.RestoreTouched(); }
            catch (Exception ex) { Log.Write("Restoring volumes failed", ex); }
        }
        _mixer.Dispose();

        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _hud.Dispose();
        _pollTimer.Dispose();
        _learnTimeout.Dispose();
        _pickerTimeout.Dispose();
        _outputTimer.Dispose();
        _icon?.Dispose();
    }

    protected override void ExitThreadCore()
    {
        Shutdown();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Shutdown();
        base.Dispose(disposing);
    }
}
