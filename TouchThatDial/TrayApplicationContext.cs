using Microsoft.Win32;

namespace TouchThatDial;

/// <summary>Owns the tray icon, menu, keyboard hook, hotkey, mixer and HUD for the lifetime of the app.</summary>
// Split by responsibility into the TrayApplicationContext.*.cs files.
internal sealed partial class TrayApplicationContext : ApplicationContext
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
    private readonly ToolStripMenuItem _resetItem;
    private readonly ToolStripMenuItem _bypassItem;
    private readonly ToolStripMenuItem _gameSourceItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly ToolStripMenuItem _startMenuItem;
    private readonly ToolStripMenuItem _desktopItem;
    private readonly Dictionary<DialMode, ToolStripMenuItem> _modeItems = new();
    private readonly ToolStripMenuItem _buttonsItem;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private AppConfig _config;
    private Icon? _icon;
    private bool _bypassed;
    private bool _shutDown;
    private static Color MediaAccent => HudOverlay.GameAccent;
    private static Color MicAccent => HudOverlay.ChatAccent;
    private static Color MasterAccent => HudOverlay.Theme.MasterAccent;
    private static Color AppAccent => HudOverlay.Theme.AppAccent;
    private static Color GrooveAccent => HudOverlay.Theme.GrooveAccent;
    private static Color OutputAccent => HudOverlay.Theme.ActiveAccent;
    private static Color AlertAccent => HudOverlay.Theme.AlertAccent;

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
        _resetItem = new ToolStripMenuItem("Reset to Center", null, (_, _) => SetBalance(0));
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
            _resetItem,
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
}
