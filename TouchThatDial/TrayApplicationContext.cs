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
    private readonly ForegroundWatcher _foreground;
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
    private readonly System.Windows.Forms.Timer _outputTimer = new() { Interval = 1_200 }; // switch once the dial rests
    private readonly System.Windows.Forms.Timer _passedTimer = new() { Interval = 250 }; // time Windows gets to act on the dial
    private int _passedDetents; // turns left to Windows since the timer started, up minus down
    private long _passedSince;
    private bool _passedLogged;
    private bool _scrubPaused; // in Master Volume by a knob press in Media Scrub; the next press goes back
    private DialMode _defaultMode; // follows Discord, see FollowDiscord
    private IReadOnlyList<OutputDevice>? _outputs; // non-null while a turn is waiting to be applied
    private int _outputIndex;
    private DialMode _beforeOutput; // the mode Audio Output was entered from; picking an output goes back to it
    private bool _pickerActive;
    private bool _pickerStuck; // opened by a tap rather than a hold
    private int _pickerIndex;
    private int _pickerTop; // first visible row of the picker list
    private AppConfig _config;
    private Icon? _icon;
    private bool _bypassed;
    private bool _shutDown;
    private int _savedBalance; // what state.json holds
    private double _exactBalance; // balance with the fraction kept, for steps like 100 / 30 detents
    private SettingsForm? _settingsForm;

    public TrayApplicationContext()
    {
        _ui = SynchronizationContext.Current!;

        _config = ConfigStore.LoadConfig(out string? configError) ?? DefaultConfig();
        Ui.Start(Ui.ParseMode(_config.AppTheme));
        _state = ConfigStore.LoadState();
        _savedBalance = _state.Balance;

        _hud = new HudOverlay();
        _mixer = new AudioMixer(_config, _state.Balance);
        _mixer.MasterVolumeChanged += OnMasterVolumeChanged;
        _foreground = new ForegroundWatcher();
        _foreground.Changed += OnForegroundChanged;
        _foreground.Changed += ClaimMediaKeys;

        _defaultMode = CurrentDefaultMode();
        _beforeOutput = _defaultMode;
        _hook = new KeyboardHook { Mode = _defaultMode };
        _hook.ActionRequested += OnDialAction;
        _hook.ButtonPressed += OnButtonPressed;
        _hook.KnobPressed += OnKnobPressed;
        _hook.HoldChanged += OnHoldChanged;
        _hook.SpotifyHoldChanged += OnSpotifyHoldChanged;
        _hook.PickerInput += OnPickerInput;
        _hook.Install();
        Log.Write($"Started. Keyboard hook installed; elevated: {Environment.IsPrivilegedProcess}; mode: {_defaultMode}");

        _learnTimeout.Tick += (_, _) => FinishLearn(null, timedOut: true);
        _pickerTimeout.Tick += (_, _) => FinishPicker();
        _outputTimer.Tick += (_, _) => ApplyOutput(announce: true);
        _passedTimer.Tick += (_, _) => CheckPassedTurns();

        _hotKey = new HotKeyWindow();
        _hotKey.Pressed += ToggleBypass;

        // ---- Menu ----
        _statusItem = new ToolStripMenuItem { Enabled = false };
        var resetItem = new ToolStripMenuItem("Reset to Center", null, (_, _) => SetBalance(0));
        _bypassItem = new ToolStripMenuItem("Pause / Bypass Hook", null, (_, _) => ToggleBypass());
        var modeItem = new ToolStripMenuItem("Dial Mode");
        foreach (DialMode mode in DialModes.All)
        {
            var item = new ToolStripMenuItem(DialModes.Name(mode), null, (_, _) => SetMode(mode, announce: true));
            _modeItems[mode] = item;
            modeItem.DropDownItems.Add(item);
        }
        _buttonsItem = new ToolStripMenuItem("Dial Buttons");
        _buttonsItem.DropDownItems.Add(InfoItem("(loading…)"));
        _gameSourceItem = new ToolStripMenuItem("Game Source");
        _gameSourceItem.DropDownItems.Add(InfoItem("(loading…)"));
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
        foreach (var item in _menu.Items.OfType<ToolStripMenuItem>().Where(i => i.HasDropDownItems)) StyleSubmenu(item);

        _tray = new NotifyIcon { ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowBalanceHud(force: true);
        };

        ApplySettings(showHotkeyErrors: true);

        _pollTimer = new System.Windows.Forms.Timer { Interval = _config.SessionRefreshMs };
        _pollTimer.Tick += (_, _) =>
        {
            SafePoll();
            FollowDiscord();
            ReturnToDefaultIfIdle();
            SaveBalanceIfChanged();
            _hook.KeepAlive();
        };
        _pollTimer.Start();
        OutputSwitcher.RefreshNames();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnded += OnSessionEnded;
        StartupRegistration.RefreshPathIfEnabled();
        StartMenuShortcut.RefreshPathIfEnabled();
        StartMenuShortcut.EnsureOnce();

        if (configError is not null)
            Notify($"config.json could not be read, using defaults.\n{configError}", ToolTipIcon.Warning);
        else if (ConfigStore.IsFirstRun)
            _ui.Post(_ => AskForDevice(), null); // once the message loop is running
    }

    /// <summary>Gives a submenu the main menu's font and rounded corners.</summary>
    private void StyleSubmenu(ToolStripMenuItem item)
    {
        var dropDown = item.DropDown;
        dropDown.HandleCreated += (_, _) => Ui.RoundCorners(dropDown.Handle);
        item.DropDownOpening += (_, _) =>
        {
            dropDown.Font = _menu.Font;
            if (dropDown.IsHandleCreated) Ui.RoundCorners(dropDown.Handle);
        };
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
        int step = _config.MasterVolumeStep;
        switch (action)
        {
            case DialAction.TowardGame: TurnBalance(-1); break;
            case DialAction.TowardChat: TurnBalance(1); break;
            case DialAction.Reset: SetBalance(0); break;
            case DialAction.MasterUp: TurnMaster(step); break;
            case DialAction.MasterDown: TurnMaster(-step); break;
            case DialAction.MasterPassedUp: PassedTurn(1); break;
            case DialAction.MasterPassedDown: PassedTurn(-1); break;
            case DialAction.MicUp: TurnMic(step); break;
            case DialAction.MicDown: TurnMic(-step); break;
            case DialAction.MediaForward: TurnScrub(forward: true); break;
            case DialAction.MediaBack: TurnScrub(forward: false); break;
            case DialAction.AppUp: TurnApp(step); break;
            case DialAction.AppDown: TurnApp(-step); break;
            case DialAction.SpotifyUp: TurnMediaApps(step); break;
            case DialAction.SpotifyDown: TurnMediaApps(-step); break;
            case DialAction.OutputNext: StepOutput(1); break;
            case DialAction.OutputPrevious: StepOutput(-1); break;
            case DialAction.GrooveUp: TurnPad(up: true); break;
            case DialAction.GrooveDown: TurnPad(up: false); break;
            case DialAction.PatternNext: ChangePattern(next: true); break;
            case DialAction.PatternPrevious: ChangePattern(next: false); break;
            case DialAction.GrooveSwitchAxis: SwitchGrooveAxis(); break;
            case DialAction.PanelNext: TurnPanel(forward: true); break;
            case DialAction.PanelPrevious: TurnPanel(forward: false); break;
        }
    }

    /// <summary>One detent of ChatMix: +1 toward Chat, -1 toward Game (the other way around with InvertDirection).</summary>
    private void TurnBalance(int direction)
    {
        if (_config.InvertDirection) direction = -direction;
        // Keep the fraction between detents, unless the balance was changed some other way.
        if (RoundBalance(_exactBalance) != _mixer.Balance) _exactBalance = _mixer.Balance;
        _exactBalance = Math.Clamp(_exactBalance + direction * _config.StepSize, ChatMix.Min, ChatMix.Max);
        SetBalance(RoundBalance(_exactBalance));
    }

    private void TurnMaster(int delta)
    {
        int level = _mixer.AdjustMaster(delta);
        UpdateIndicators();
        if (level >= 0 && _config.ShowHud) _hud.ShowLevel("MASTER", null, level, MasterAccent);
    }

    /// <summary>A turn went to Windows. Gives it a moment, then <see cref="CheckPassedTurns"/> looks whether it did anything.</summary>
    private void PassedTurn(int direction)
    {
        if (!_passedTimer.Enabled)
        {
            _passedDetents = 0;
            _passedSince = _hook.LastUsed;
            _passedTimer.Start();
        }
        _passedDetents += direction;
    }

    /// <summary>
    /// Changes the master volume here if Windows ignored the volume keys. It hands them to the window in front and the
    /// desktop shell, and right after signing in neither may be there to act on them. Some apps also keep the keys for
    /// themselves. Without the HUD: PassThrough means Windows' own volume display, not this app's.
    /// </summary>
    private void CheckPassedTurns()
    {
        _passedTimer.Stop();
        if (_shutDown || _passedDetents == 0 || !_mixer.WatchingMaster || _mixer.LastMasterChange >= _passedSince) return;
        // Nothing changes at the end of the range either.
        int level = _mixer.GetMasterLevel();
        if (level < 0 || (_passedDetents > 0 ? level >= 100 : level <= 0)) return;
        if (!_passedLogged) Log.Write($"Windows didn't act on the volume keys (in front: '{MediaScrub.ForegroundProcessName()}'); changing the volume directly");
        _passedLogged = true;
        _mixer.AdjustMaster(_passedDetents * _config.MasterVolumeStep);
        UpdateIndicators();
    }

    private void TurnMic(int delta)
    {
        _micLevel = _mixer.AdjustMic(delta);
        UpdateIndicators();
        if (_micLevel < 0) _hud.ShowMessage("MIC VOLUME", "No microphone found", AlertAccent);
        else if (_config.ShowHud) _hud.ShowLevel("MIC", null, _micLevel, MicAccent);
    }

    private void TurnScrub(bool forward)
    {
        var result = MediaScrub.Seek(forward != _config.InvertDirection);
        if (_config.ShowHud) _hud.ShowScrub(result, MediaAccent);
    }

    private void TurnApp(int delta)
    {
        AppVolumeResult? result = null;
        try { result = _mixer.AdjustForegroundApp(delta); }
        catch (Exception ex) { Log.Write("App volume change failed", ex); }
        _appLevel = result?.Level ?? -1;
        UpdateIndicators();

        if (!_config.ShowHud) return;
        if (result is not { } app) _hud.ShowMessage("APP VOLUME", "No foreground app", AlertAccent);
        else if (app.Level < 0) _hud.ShowMessage("APP VOLUME", $"{app.App} isn't playing audio", AlertAccent);
        else _hud.ShowLevel("APP VOLUME", app.App, app.Level, AppAccent);
    }

    private void TurnPad(bool up)
    {
        bool sent = GrooveBox.TurnPad(up);
        if (!_config.ShowHud) return;
        if (sent && GrooveBox.OnSquelch) _hud.ShowNudge("SQUELCH", up ? "MORE" : "LESS", up, GrooveAccent);
        else if (sent) _hud.ShowNudge("FILTER", up ? "OPEN" : "CLOSE", up, GrooveAccent);
        else ShowGrooveNotInFront();
    }

    private void ChangePattern(bool next)
    {
        bool sent = GrooveBox.ChangePattern(next);
        if (!_config.ShowHud) return;
        if (sent) _hud.ShowNudge("PATTERN", next ? "NEXT" : "BACK", next, GrooveAccent);
        else ShowGrooveNotInFront();
    }

    private void SwitchGrooveAxis()
    {
        bool switched = GrooveBox.SwitchAxis();
        if (!_config.ShowHud) return;
        if (switched) _hud.ShowMessage("GROOVEBOX", GrooveBox.OnSquelch ? "Dial works the squelch" : "Dial works the filter", GrooveAccent);
        else ShowGrooveNotInFront();
    }

    private void ShowGrooveNotInFront() =>
        _hud.ShowMessage("GROOVEBOX", "Four on the Floor isn't in front", AlertAccent);

    private void TurnPanel(bool forward)
    {
        bool turned = StatsquatchStrip.Turn(forward);
        if (!_config.ShowHud) return;
        if (turned) _hud.ShowNudge("PANEL", forward ? "NEXT" : "BACK", forward, AppAccent);
        else _hud.ShowMessage("STATSQUATCH", "The strip isn't showing a second panel", AlertAccent);
    }

    /// <summary>Spotify and browsers (YouTube), while a ToggleSpotify button has them switched on.</summary>
    private void TurnMediaApps(int delta)
    {
        IReadOnlyList<AppVolumeResult> apps = Array.Empty<AppVolumeResult>();
        try { apps = _mixer.AdjustMediaApps(delta); }
        catch (Exception ex) { Log.Write("Spotify / YouTube volume change failed", ex); }

        if (!_config.ShowHud) return;
        if (apps.Count == 0) _hud.ShowMessage("SPOTIFY / YOUTUBE", "Nothing is playing audio", AlertAccent);
        else if (apps.Count == 1) _hud.ShowLevel("MEDIA", apps[0].App, apps[0].Level, AppAccent);
        else _hud.ShowMessage("SPOTIFY / YOUTUBE", string.Join("  ·  ", apps.Select(a => $"{a.App} {a.Level}%")), AppAccent);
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
    private static Color GrooveAccent => HudOverlay.Theme.GrooveAccent;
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
        if (_shutDown) return;
        // The button overrides whatever menu is up: drop the mode picker, and settle a waiting output switch now
        // so its list doesn't come back over the volume.
        bool pickerWasOpen = _pickerActive;
        CancelPicker();
        ApplyOutput(announce: false);

        if (!_config.ShowHud && !pickerWasOpen) return;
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

    /// <summary>
    /// Highlights the next / previous output. Windows only switches once the dial rests, so passing over a device
    /// doesn't select it.
    /// </summary>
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
        ShowOutputList("AUDIO OUTPUT  ·  stop turning to switch", _outputs, _outputIndex);
        _outputTimer.Start();
    }

    /// <summary>Shows every output with one highlighted, and leaves the list up long enough to read and keep turning.</summary>
    private void ShowOutputList(string title, IReadOnlyList<OutputDevice> outputs, int index)
    {
        const int rows = HudOverlay.PickerVisibleRows;
        int top = Math.Clamp(index - rows / 2, 0, Math.Max(0, outputs.Count - rows));
        _hud.ShowList(title, outputs.Select(d => d.Name).ToList(), index, top, OutputAccent, holdMs: 5_000);
    }

    /// <summary>
    /// Switches Windows to the highlighted output and puts the dial back in the mode it was in before Audio Output
    /// (a no-op if none is waiting). If switching fails the dial stays in Audio Output, to try another.
    /// </summary>
    private void ApplyOutput(bool announce)
    {
        _outputTimer.Stop();
        if (_outputs is null) return;
        var device = _outputs[_outputIndex];
        _outputs = null;
        OutputSwitcher.RefreshNames(); // picks up renamed devices for next time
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
        _mixer.CheckDevices(); // Windows' own report of the change may come a moment later
        SafePoll(); // give apps on the new device the ChatMix blend right away
        if (_hook.Mode == DialMode.Output)
        {
            if (_beforeOutput == DialMode.App) _appLevel = -1; // a different app may be in front by now
            _hook.Mode = _beforeOutput;
            ClaimMediaKeys();
        }
        UpdateIndicators();
        if (announce) _hud.ShowMessage("OUTPUT SWITCHED", $"{device.Name}  ·  dial is back in {DialModes.Name(_hook.Mode)}", OutputAccent);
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
                FinishPicker(closeHook: false); // the hook has already closed its own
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
    private void FinishPicker(bool closeHook = true)
    {
        _pickerTimeout.Stop();
        if (!_pickerActive) return;
        _pickerActive = false;
        if (closeHook) _hook.ClosePicker();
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

    private IReadOnlyList<DialMode> PickerOrder => DialModes.Resolve(_config.PickerModes);

    private IReadOnlyList<DialMode> CycleOrder => DialModes.Resolve(_config.CycleModes);

    /// <summary>
    /// The knob press cycles modes, except in Media Scrub: there it goes to Master Volume and back, to change the volume
    /// of what is playing.
    /// </summary>
    private void OnKnobPressed()
    {
        if (_shutDown) return;
        if (_scrubPaused)
        {
            SetMode(DialMode.Media, announce: true);
        }
        else if (_hook.Mode == DialMode.Media && ModeButtonAssigned)
        {
            SetMode(DialMode.Master, announce: false);
            _scrubPaused = true;
            if (_config.ShowHud) _hud.ShowMessage("MASTER VOLUME", "Press the dial again to go back to Media Scrub", MasterAccent);
        }
        else
        {
            CycleToNextMode();
        }
    }

    /// <summary>A button can choose any mode. Without one, the knob press has to keep cycling or it couldn't leave Media Scrub.</summary>
    private bool ModeButtonAssigned =>
        _config.ButtonBindings.Select(b => b.Action).Concat(_config.ChordBindings.Select(c => c.Action))
            .Any(a => a is ButtonAction.ModePicker or ButtonAction.CycleMode or ButtonAction.ToggleMode);

    private void CycleToNextMode()
    {
        var order = CycleOrder;
        // Not in the cycle (-1, e.g. picked from the menu) → start at the first mode in the cycle.
        int index = order.ToList().IndexOf(_hook.Mode);
        SetMode(order[(index + 1) % order.Count], announce: true);
    }

    private void SetMode(DialMode mode, bool announce)
    {
        if (mode == DialMode.App) _appLevel = -1; // a different app may be in front by now
        ApplyOutput(announce: false); // leaving Audio Output mode keeps the highlighted device
        if (mode == DialMode.Output && _hook.Mode != DialMode.Output) _beforeOutput = _hook.Mode;
        _hook.Touch(); // so a mode just chosen gets the full idle time
        _hook.SpotifyOff(); // choosing a mode takes the dial back from Spotify / YouTube
        _hook.Mode = mode;
        _scrubPaused = false;
        ClaimMediaKeys();
        UpdateIndicators();
        if (announce) AnnounceMode(mode, holding: false);
    }

    /// <summary>GrooveBox mode with the groovebox in front: get the media keys before a music player does.</summary>
    private void ClaimMediaKeys()
    {
        if (!_shutDown && _hook.Mode == DialMode.GrooveBox && GrooveBox.InFront) _hook.MoveToFront();
    }

    /// <summary>ChatMix while in a Discord voice chat, else Master Volume: with nobody to talk to there is nothing to mix.</summary>
    private DialMode CurrentDefaultMode() => _mixer.DiscordInVoice() ? DialMode.ChatMix : DialMode.Master;

    private bool _voiceChatGone; // the last poll didn't find the Discord voice chat there was before

    /// <summary>
    /// Joined or left a Discord voice chat: moves the dial to the new default mode, unless it is in a mode someone chose instead.
    /// Silently, for the same reason as <see cref="ReturnToDefaultIfIdle"/>.
    /// </summary>
    private void FollowDiscord()
    {
        if (_shutDown) return;
        DialMode mode;
        try { mode = CurrentDefaultMode(); }
        catch (Exception ex) { Log.Write("Looking for a Discord voice chat failed", ex); return; }
        // Discord stops recording for a moment when the microphone changes, so only a second look in a row counts as leaving.
        bool gone = mode != _defaultMode && mode == DialMode.Master;
        bool firstLook = gone && !_voiceChatGone;
        _voiceChatGone = gone;
        if (mode == _defaultMode || firstLook) return;
        if (_hook.Mode == _defaultMode && !_scrubPaused)
        {
            if (DialBusy || _hook.SpotifyOn) return; // tried again on the next poll
            SetMode(mode, announce: false);
        }
        if (_beforeOutput == _defaultMode) _beforeOutput = mode;
        _defaultMode = mode;
        Log.Write($"Discord voice chat {(mode == DialMode.ChatMix ? "joined" : "left")}: default mode is now {mode}, dial is in {_hook.Mode}");
    }

    /// <summary>Something is still waiting on the dial, so its mode shouldn't change by itself.</summary>
    private bool DialBusy => _pickerActive || _outputs is not null || _hook.HoldingMaster || _hook.IsLearning || _hook.Measuring;

    /// <summary>
    /// Puts an abandoned dial back on the default mode. Silently: nobody is using it, and a HUD would pop up over
    /// whatever is on screen. The tray icon shows the change. Media Scrub stays: watching something leaves the dial alone
    /// for long stretches.
    /// </summary>
    private void ReturnToDefaultIfIdle()
    {
        int seconds = _config.MasterAfterIdleSeconds;
        if (_shutDown || _bypassed || seconds == 0) return;
        // Playing the groovebox with the mouse, keys or pads isn't leaving the dial. The idle time starts once another
        // window is in front.
        if (_hook.Mode == DialMode.GrooveBox && GrooveBox.InFront) _hook.Touch();
        if (Environment.TickCount64 - _hook.LastUsed < seconds * 1000L) return;
        if ((_hook.Mode == _defaultMode && !_hook.SpotifyOn && !_scrubPaused) || DialBusy) return;
        if (_hook.Mode == DialMode.Media || _scrubPaused)
        {
            if (!_hook.SpotifyOn) return;
            _hook.SpotifyOff();
            UpdateIndicators();
            Log.Write($"Dial idle for {seconds}s: Spotify / YouTube off, staying in {_hook.Mode}");
            return;
        }
        SetMode(_defaultMode, announce: false);
        Log.Write($"Dial idle for {seconds}s: back to {_defaultMode}");
    }

    private void AnnounceMode(DialMode mode, bool holding)
    {
        if (!_config.ShowHud) return;
        string position = CyclePosition(mode);
        switch (mode)
        {
            case DialMode.ChatMix:
                ShowBalanceHud(force: false);
                break;
            case DialMode.Media:
                _hud.ShowMessage("MEDIA SCRUB MODE", $"Dial seeks the foreground player{position}", MediaAccent);
                break;
            case DialMode.App:
                _hud.ShowMessage("APP VOLUME MODE", $"Dial controls the foreground app's volume{position}", AppAccent);
                break;
            case DialMode.GrooveBox:
                _hud.ShowMessage("GROOVEBOX MODE", $"Dial works the groovebox {(GrooveBox.OnSquelch ? "squelch" : "filter")}{position}", GrooveAccent);
                break;
            case DialMode.Statsquatch:
                _hud.ShowMessage("STATSQUATCH MODE", $"Dial changes the strip's second panel{position}", AppAccent);
                break;
            case DialMode.Output:
                IReadOnlyList<OutputDevice> outputs = Array.Empty<OutputDevice>();
                int current = -1;
                try { (outputs, current) = OutputSwitcher.List(); }
                catch (Exception ex) { Log.Write("Listing output devices failed", ex); }
                if (outputs.Count == 0) _hud.ShowMessage("AUDIO OUTPUT MODE", "No output device found", AlertAccent);
                else ShowOutputList($"AUDIO OUTPUT MODE{position}", outputs, current);
                break;
            case DialMode.Mic:
                _micLevel = _mixer.GetMicLevel();
                string level = _micLevel >= 0 ? $"{_micLevel}%" : "no microphone found";
                _hud.ShowMessage("MIC VOLUME MODE", $"Dial controls the microphone ({level}){position}", MicAccent);
                break;
            default:
                string how = _config.MasterVolumeMethod == MasterVolumeMethod.Direct ? "this app" : "Windows";
                string detail = holding
                    ? "Release the button to go back to ChatMix"
                    : $"Dial controls master volume ({how}){position}";
                _hud.ShowMessage("MASTER VOLUME MODE", detail, MasterAccent);
                break;
        }
    }

    /// <summary>"  ·  mode 2 of 3" when the mode is part of a cycle of more than one mode.</summary>
    private string CyclePosition(DialMode mode)
    {
        var order = CycleOrder;
        int index = order.ToList().IndexOf(mode);
        return index >= 0 && order.Count > 1 ? $"  ·  mode {index + 1} of {order.Count}" : "";
    }

    private void RebuildButtonsMenu()
    {
        ClearMenu(_buttonsItem);
        var items = _buttonsItem.DropDownItems;
        bool anyAssigned = _config.ButtonBindings.Count > 0 || _config.ChordBindings.Count > 0;

        static string Source(bool dialOnly) => dialOnly ? " (dial only)" : " (KEYBOARD TOO)";
        if (!anyAssigned) items.Add(InfoItem("(no buttons assigned)"));
        foreach (var b in _config.ButtonBindings)
            items.Add(InfoItem($"{b.Key}{Source(b.DialOnly)}  →  {ButtonBinding.Describe(b.Action)}"));
        foreach (var c in _config.ChordBindings)
            items.Add(InfoItem($"{c.KeyA} + {c.KeyB}{Source(c.DialOnly)}  →  {ButtonBinding.Describe(c.Action)}"));

        items.Add(new ToolStripSeparator());
        foreach (ButtonAction action in Enum.GetValues<ButtonAction>())
        {
            if (action == ButtonAction.ToggleMode) continue; // legacy alias of CycleMode
            items.Add(new ToolStripMenuItem($"Assign: {ButtonBinding.Describe(action)}…", null, (_, _) => BeginLearn(action)));
        }
        items.Add(new ToolStripMenuItem("Assign: Reset to Center (2 buttons)…", null,
            (_, _) => BeginLearn(ButtonAction.ResetBalance, chord: true)));

        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem("Use Ulanzi D100H Preset (replaces all)", null, (_, _) => ApplyD100HPreset()));
        items.Add(new ToolStripMenuItem("Clear All Assignments", null, (_, _) => ClearBindings()) { Enabled = anyAssigned });
    }

    /// <summary>A greyed-out menu line that only shows information.</summary>
    private static ToolStripMenuItem InfoItem(string text) => new(text) { Enabled = false };

    private static void ClearMenu(ToolStripMenuItem menu)
    {
        foreach (var old in menu.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        menu.DropDownItems.Clear();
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
        if (!dialOnly && KeySpec.IsShortcut(spec))
        {
            _chordFirst = null;
            _hud.ShowMessage("KEYBOARD SHORTCUT",
                $"Assigning {spec} would break it everywhere  ·  D100H? Use its preset first", AlertAccent);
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

    /// <summary>Assigns the D100H's side buttons (Ctrl+Y = Mode Picker, Ctrl+V = Reset, Ctrl+Z = Spotify / YouTube), replacing everything else.</summary>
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
            if (ConfigStore.SaveConfig(config) is { } backup)
            {
                Log.Write($"config.json had an error; kept a copy at {backup}");
                Notify($"config.json had an error and was replaced. Your old file is saved as {Path.GetFileName(backup)}.",
                    ToolTipIcon.Warning);
            }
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
            _hud.ShowMessage("CHATMIX ACTIVE", $"Dial controls Game / Chat  ·  {ChatMix.Describe(_mixer.Balance)}",
                HudOverlay.Theme.ActiveAccent);
    }

    // ---- Menu ---------------------------------------------------------------------

    private void OnMenuOpening()
    {
        SafePoll();
        UpdateIndicators();
        ShowChecked(_startupItem, StartupRegistration.IsEnabled, "startup entry");
        ShowChecked(_startMenuItem, StartMenuShortcut.Exists, "Start menu shortcut");
        ShowChecked(_desktopItem, StartMenuShortcut.DesktopExists, "desktop shortcut");
        RebuildGameSourceMenu();
        RebuildButtonsMenu();
    }

    private static void ShowChecked(ToolStripMenuItem item, Func<bool> isEnabled, string what)
    {
        try { item.Checked = isEnabled(); }
        catch (Exception ex) { Log.Write($"Reading {what} failed", ex); }
    }

    private void RebuildGameSourceMenu()
    {
        ClearMenu(_gameSourceItem);
        var items = _gameSourceItem.DropDownItems;

        string? selected = _config.GameProcess;
        items.Add(new ToolStripMenuItem("All Other Apps (Auto)", null, (_, _) => SetGameSource(null)) { Checked = selected is null });
        items.Add(new ToolStripSeparator());

        var running = _mixer.GetGameSourceCandidates().ToList();
        var names = running.ToList();
        if (selected is not null && !ProcessNames.Contains(running, selected)) names.Insert(0, selected);
        if (names.Count == 0) items.Add(InfoItem("(no other apps playing audio)"));

        foreach (string name in names)
        {
            string text = ProcessNames.Contains(running, name) ? name : $"{name} (not running)";
            items.Add(new ToolStripMenuItem(text, null, (_, _) => SetGameSource(name))
            {
                Checked = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase),
            });
        }
    }

    private void SetGameSource(string? processName)
    {
        UpdateConfigOnDisk(config => config.GameProcess = processName);
        ShowBalanceHud(force: false);
    }

    private void ToggleStartup() => Toggle(_startupItem, StartupRegistration.IsEnabled, StartupRegistration.SetEnabled,
        "startup entry", "startup setting");

    private void ToggleStartMenu() => Toggle(_startMenuItem, StartMenuShortcut.Exists, StartMenuShortcut.SetEnabled,
        "Start menu shortcut", "Start menu shortcut");

    private void ToggleDesktopShortcut() => Toggle(_desktopItem, StartMenuShortcut.DesktopExists, StartMenuShortcut.SetDesktopEnabled,
        "desktop shortcut", "desktop shortcut");

    /// <summary>Flips a Windows integration on or off, reporting a failure to the log and the user.</summary>
    private void Toggle(ToolStripMenuItem item, Func<bool> isEnabled, Action<bool> setEnabled, string logName, string userName)
    {
        try
        {
            bool enable = !isEnabled();
            setEnabled(enable);
            item.Checked = enable;
        }
        catch (Exception ex)
        {
            Log.Write($"Changing {logName} failed", ex);
            Notify($"Could not change the {userName}: {ex.Message}", ToolTipIcon.Error);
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
                config.Font = result.HudFont;
                config.HudOpacity = result.Opacity;
                config.AppTheme = result.AppTheme.ToString();
                config.CycleModes = result.CycleModes;
                config.PickerModes = result.PickerModes;
                config.ButtonBindings = result.Buttons;
                config.ChordBindings = result.Chords;
                config.WheelPress = result.WheelPress;
                config.MasterAfterIdleSeconds = result.IdleSeconds;
                config.MasterVolumeMethod = result.MasterMethod;
                config.DiscordBackgroundVolume = result.DiscordBackgroundVolume;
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

        _hook.ChordWindowMs = (uint)_config.ChordWindowMs;
        _hook.DialShortcutMaxGapMs = (uint)_config.DialShortcutMaxGapMs;
        var invalid = ApplyBindings();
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

    /// <summary>Gives the hook the configured buttons and combos. Returns the ones it can't use.</summary>
    private List<string> ApplyBindings()
    {
        var invalid = new List<string>();

        var buttons = new List<ResolvedBinding>();
        foreach (var b in _config.ButtonBindings)
        {
            if (KeySpec.TryParseButton(b.Key, out uint mods, out int vk))
                buttons.Add(new ResolvedBinding(vk, mods, b.Action, b.DialOnly, b.Key));
            else
                invalid.Add(b.Key);
        }

        var chords = new List<ResolvedChord>();
        foreach (var c in _config.ChordBindings)
        {
            bool oneShot = c.Action is ButtonAction.CycleMode or ButtonAction.ToggleMode or ButtonAction.ChatMixMode
                or ButtonAction.MasterMode or ButtonAction.TogglePause or ButtonAction.ResetBalance;
            if (oneShot && KeySpec.TryParseButton(c.KeyA, out uint modsA, out int vkA)
                        && KeySpec.TryParseButton(c.KeyB, out uint modsB, out int vkB))
                chords.Add(new ResolvedChord(vkA, modsA, vkB, modsB, c.Action, c.DialOnly));
            else
                invalid.Add($"{c.KeyA} + {c.KeyB}");
        }

        _hook.Bindings = buttons;
        _hook.Chords = chords;

        static string Scope(bool dialOnly) => dialOnly ? "/dial" : "/ANY";
        string buttonList = string.Join(", ", buttons.Select(b => $"{b.Spec}{Scope(b.DialOnly)}->{b.Action}"));
        string chordList = string.Join(", ", _config.ChordBindings.Select(c => $"{c.KeyA}+{c.KeyB}{Scope(c.DialOnly)}"));
        Log.Write($"Bindings: [{buttonList}]  Chords: [{chordList}]");
        return invalid;
    }

    private void ApplyThemeFromConfig()
    {
        Ui.SetMode(Ui.ParseMode(_config.AppTheme));
        var theme = HudTheme.Find(_config.Theme).WithShape(HudShapes.Parse(_config.Shape)).WithFont(_config.Font).WithOpacity(_config.HudOpacity);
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
        var mode = _hook.EffectiveMode;
        if (mode == DialMode.Mic && _micLevel < 0) _micLevel = _mixer.GetMicLevel();

        string balance = ChatMix.Describe(_mixer.Balance);
        string mic = _micLevel >= 0 ? $"{_micLevel}%" : "n/a";
        string output = mode == DialMode.Output ? OutputSwitcher.CurrentName() ?? "none" : "";

        _statusItem.Text = _bypassed ? $"Balance: {balance} — PAUSED" : mode switch
        {
            DialMode.Media => "Media Scrub mode",
            DialMode.App => "App Volume mode",
            DialMode.GrooveBox => "GrooveBox mode",
            DialMode.Statsquatch => "Statsquatch mode",
            DialMode.Output => $"Output: {output.Replace("&", "&&")} — Audio Output mode",
            DialMode.Mic => $"Mic volume: {mic} — Mic Volume mode",
            DialMode.Master => $"Balance: {balance} — Master Volume mode",
            _ => $"Balance: {balance}",
        };
        _bypassItem.Checked = _bypassed;
        foreach (var (itemMode, item) in _modeItems) item.Checked = _hook.Mode == itemMode;

        var (gameCount, chatCount) = mode == DialMode.ChatMix ? _mixer.BucketCounts() : default;
        string tip = _bypassed ? $"Touch That Dial — paused\n{balance}" : mode switch
        {
            DialMode.Media => "Touch That Dial — Media Scrub mode",
            DialMode.App => "Touch That Dial — App Volume mode",
            DialMode.GrooveBox => "Touch That Dial — GrooveBox mode",
            DialMode.Statsquatch => "Touch That Dial — Statsquatch mode",
            DialMode.Output => $"Touch That Dial — Audio Output mode\n{output}",
            DialMode.Mic => $"Touch That Dial — Mic Volume mode\n{mic}",
            DialMode.Master => $"Touch That Dial — Master Volume mode\n{balance}",
            _ => $"Touch That Dial\n{balance}\nGame: {_config.GameProcess ?? "Auto"} ({gameCount}) · Chat: {chatCount}",
        };
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;

        int micLevel = mode == DialMode.Mic ? _micLevel : -1;
        int volumeLevel = mode == DialMode.Master ? _mixer.GetMasterLevel() : mode == DialMode.App ? _appLevel : -1;
        // Everything the icon shows. Handing the taskbar a new one is only worth it when something changed.
        var look = (mode, _bypassed, _mixer.Balance, micLevel, volumeLevel, HudOverlay.TrayGame, HudOverlay.TrayChat);
        if (_icon is not null && look == _iconLook) return;
        _iconLook = look;

        var old = _icon;
        _icon = TrayIconRenderer.Create(_mixer.Balance, _bypassed,
            masterMode: mode == DialMode.Master,
            micLevel: micLevel,
            mediaMode: mode == DialMode.Media,
            appMode: mode == DialMode.App,
            volumeLevel: volumeLevel,
            outputMode: mode == DialMode.Output,
            grooveMode: mode == DialMode.GrooveBox,
            stripMode: mode == DialMode.Statsquatch);
        _tray.Icon = _icon;
        old?.Dispose();
    }

    private (DialMode, bool, int, int, int, Color, Color) _iconLook;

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

    /// <summary>Saves the balance soon after a change, not only on exit, so it survives a crash. Never while the dial is turning.</summary>
    private void SaveBalanceIfChanged()
    {
        if (_shutDown || _state.Balance == _savedBalance || Environment.TickCount64 - _hook.LastUsed < 2000) return;
        _savedBalance = _state.Balance; // even if it fails: exiting tries again
        ConfigStore.SaveState(_state);
    }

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

    private void OnForegroundChanged()
    {
        if (_shutDown) return;
        try { _mixer.FollowForeground(); }
        catch (Exception ex) { Log.Write("Adjusting Discord's sounds failed", ex); }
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
            _mixer.CheckDevices();
            SafePoll();
            UpdateIndicators(); // re-installing let go of any held button
        }, null);
    }

    // Ended, not Ending: a shutdown can still be cancelled while it is only ending, which would leave a dead app running.
    private void OnSessionEnded(object? sender, SessionEndedEventArgs e) => _ui.Send(_ => Shutdown(), null);

    // ---- Shutdown -----------------------------------------------------------------------

    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnded -= OnSessionEnded;
        _pollTimer.Stop();
        _learnTimeout.Stop();
        _outputTimer.Stop();
        _passedTimer.Stop();

        // Each step on its own, so one failing can't leave the apps turned down or the tray icon behind.
        ConfigStore.SaveState(_state);
        Try("Closing the windows", () =>
        {
            _devicePage?.BoundDialog?.Close();
            _settingsForm?.Close();
        });
        Try("Removing the foreground watch", _foreground.Dispose);
        Try("Removing the keyboard hook", _hook.Dispose);
        Try("Removing the hotkey", _hotKey.Dispose);
        if (_config.RestoreVolumesOnExit) Try("Restoring volumes", _mixer.RestoreTouched);
        Try("Closing the audio devices", _mixer.Dispose);

        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _hud.Dispose();
        _pollTimer.Dispose();
        _learnTimeout.Dispose();
        _pickerTimeout.Dispose();
        _outputTimer.Dispose();
        _passedTimer.Dispose();
        _icon?.Dispose();
    }

    private static void Try(string what, Action step)
    {
        try { step(); }
        catch (Exception ex) { Log.Write($"{what} failed", ex); }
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
