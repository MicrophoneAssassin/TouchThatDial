using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace TouchThatDial;

/// <summary>The settings chosen in the Settings window. A null color means "use the theme's".</summary>
/// <param name="CycleModes">Modes the switcher button steps through, in order; null = the default modes.</param>
/// <param name="PickerModes">Modes the Mode Picker lists, in order; null = the default modes.</param>
internal sealed record SettingsResult(Color? GameColor, Color? ChatColor, int DetentsToFull, HudTheme Theme, HudShape Shape,
    List<DialMode>? CycleModes, List<DialMode>? PickerModes, List<ButtonBinding> Buttons, List<ChordBinding> Chords, int Opacity,
    WheelPressAction WheelPress, int ShortcutGapMs, AppThemeMode AppTheme,
    int IdleSeconds, string HudFont, int DiscordBackgroundVolume, MasterVolumeMethod MasterMethod);

/// <summary>
/// Settings window: a sidebar with one page each for the look of the HUD (theme gallery, shape, font, colors, live preview),
/// the modes the switcher steps through, the dial's buttons, and how far the dial turns to reach 100%.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly KeyboardHook _hook;
    private readonly Action<SettingsResult> _save;
    private readonly Action<HudTheme, Color, Color> _previewTheme;

    private HudTheme _theme;
    private HudShape _shape;
    private string _font;
    private Color? _game; // null = the theme's own color
    private Color? _chat;

    private Color Game => _game ?? _theme.DefaultGame;
    private Color Chat => _chat ?? _theme.DefaultChat;

    /// <summary>Logical (96 dpi) window size; OnLoad shrinks it on screens it wouldn't fit, and the pages scroll.</summary>
    private const int WindowWidth = 780;
    private const int WindowHeight = 660;
    private const int TextWidth = 530;

    private readonly TableLayoutPanel _nav;
    private readonly Panel _pageHost;
    private readonly List<ThemeTile> _themeTiles = new();
    private readonly ComboBox _shapeBox;
    private readonly ComboBox _fontBox;
    private readonly ModernSlider _opacity;
    private readonly ComboBox _appTheme;
    private readonly Label _opacityLabel;

    private readonly ModernButton _gameButton;
    private readonly ModernButton _chatButton;
    private readonly Label _gameHex;
    private readonly Label _chatHex;
    private readonly PreviewPanel _preview;
    private readonly ModernSlider _previewBalance;

    private readonly Dictionary<DialMode, CheckBox> _modeBoxes = new();
    private readonly List<DialMode>? _savedCycle;
    private readonly Dictionary<DialMode, CheckBox> _pickerBoxes = new();
    private readonly List<DialMode>? _savedPicker;

    private readonly List<ButtonBinding> _buttons;
    private readonly List<ChordBinding> _chords;
    private readonly TableLayoutPanel _buttonRows;
    private readonly ComboBox _assignAction;
    private readonly Button _assignButton;
    private readonly Label _assignStatus;
    private bool _learning;
    private readonly CheckBox _sideButtons;
    private readonly int _savedGapMs;
    private readonly ComboBox _wheelPress;
    private readonly ComboBox _idle;
    private readonly ComboBox _masterMethod;
    private readonly List<int> _idleChoices; // seconds, matching _idle's items

    private readonly ComboBox _discord;
    private readonly List<int> _discordChoices; // percent, matching _discord's items

    private readonly NumericUpDown _detents;
    private readonly Label _perDetent;
    private readonly RadioButton _endToEnd;
    private readonly RadioButton _centerToEnd;
    private readonly Button _measureButton;
    private readonly Button _cancelMeasureButton;
    private readonly Label _measureStatus;

    private bool _measuring;
    private int _position, _min, _max;

    /// <param name="preview">Called whenever the theme or colors change, to show them on the tray icon before Save.</param>
    public SettingsForm(AppConfig config, KeyboardHook hook, Action<SettingsResult> save, Action<HudTheme, Color, Color> preview)
    {
        _hook = hook;
        _save = save;
        _previewTheme = preview;
        _theme = HudTheme.Find(config.Theme);
        _shape = HudShapes.Parse(config.Shape);
        _font = HudFonts.Find(config.Font)?.Family ?? HudFonts.ThemeDefault;
        _game = HudTheme.IsDefaultColor(config.GameColor, AppConfig.DefaultGameColor) ? null : ColorText.Parse(config.GameColor, AppConfig.DefaultGameColor);
        _chat = HudTheme.IsDefaultColor(config.ChatColor, AppConfig.DefaultChatColor) ? null : ColorText.Parse(config.ChatColor, AppConfig.DefaultChatColor);

        SuspendLayout(); // until every control is in: autoscaling runs once, on the first layout
        Text = "Touch That Dial — Settings";
        Font = Ui.Body(9f);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        ClientSize = new Size(WindowWidth, WindowHeight);
        try { Icon = TrayIconRenderer.Create(0, bypassed: false, masterMode: false, size: SystemInformation.IconSize.Width); } catch { /* cosmetic */ }

        _pageHost = new Panel { Dock = DockStyle.Fill };
        _nav = new TableLayoutPanel
        {
            Dock = DockStyle.Left, Width = 168, ColumnCount = 1, Padding = new Padding(10, 16, 8, 8),
            Tag = Ui.SurfaceTag,
        };

        // ---- Appearance: theme -----------------------------------------------------------
        var gallery = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0) };
        foreach (var theme in HudTheme.All)
        {
            var tile = new ThemeTile(theme) { Checked = theme == _theme };
            tile.CheckedChanged += (_, _) =>
            {
                if (tile.Checked) { _theme = tile.HudTheme; RefreshColors(); }
            };
            _themeTiles.Add(tile);
            gallery.Controls.Add(tile);
        }
        _shapeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Anchor = AnchorStyles.Left };
        foreach (var shape in HudShapes.All) _shapeBox.Items.Add(HudShapes.Name(shape));
        _shapeBox.SelectedIndex = Math.Max(0, HudShapes.All.ToList().IndexOf(_shape));
        _shapeBox.SelectedIndexChanged += (_, _) =>
        {
            if (_shapeBox.SelectedIndex >= 0) { _shape = HudShapes.All[_shapeBox.SelectedIndex]; RefreshPreview(); }
        };
        _fontBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Anchor = AnchorStyles.Left, AccessibleName = "HUD font",
        };
        _fontBox.Items.Add("Theme's own");
        foreach (var font in HudFonts.All) _fontBox.Items.Add(font.Family);
        _fontBox.SelectedIndex = Math.Max(0, _fontBox.Items.IndexOf(_font));
        _fontBox.SelectedIndexChanged += (_, _) =>
        {
            _font = _fontBox.SelectedIndex > 0 ? (string)_fontBox.SelectedItem! : HudFonts.ThemeDefault;
            RefreshPreview();
        };
        _opacity = new ModernSlider
        {
            Minimum = 20, Maximum = 100, Value = Math.Clamp(config.HudOpacity, 20, 100),
            SmallChange = 5, LargeChange = 10, Size = new Size(260, 28), AccessibleName = "HUD opacity",
        };
        _appTheme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Anchor = AnchorStyles.Left };
        foreach (var mode in Enum.GetValues<AppThemeMode>()) _appTheme.Items.Add(Ui.ModeName(mode));
        _appTheme.SelectedIndex = (int)Ui.ParseMode(config.AppTheme);
        _appTheme.SelectedIndexChanged += (_, _) =>
        {
            if (_appTheme.SelectedIndex >= 0) Ui.SetMode((AppThemeMode)_appTheme.SelectedIndex); // previews live; the tray restores it on Cancel
        };
        _opacityLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Left };
        _opacity.ValueChanged += (_, _) => RefreshPreview();
        // ---- Colors ----------------------------------------------------------------------
        _gameButton = SwatchButton();
        _gameButton.Click += (_, _) => PickColor(isGame: true);
        _gameHex = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 0, 18, 0) };
        _chatButton = SwatchButton();
        _chatButton.Click += (_, _) => PickColor(isGame: false);
        _chatHex = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 0, 0, 0) };

        var swap = new ModernButton { Text = "Swap", AutoSize = true };
        swap.Click += (_, _) => { (_game, _chat) = (Chat, Game); RefreshColors(); };
        var defaults = new ModernButton { Text = "Use Theme Colors", AutoSize = true };
        defaults.Click += (_, _) =>
        {
            _game = null;
            _chat = null;
            RefreshColors();
        };

        _preview = new PreviewPanel { Margin = new Padding(3, 0, 3, 0) };
        _previewBalance = new ModernSlider
        {
            Minimum = ChatMix.Min, Maximum = ChatMix.Max, Value = -40,
            SmallChange = 5, LargeChange = 25, Size = new Size(TextWidth, 28), Margin = new Padding(3, 4, 3, 0),
            AccessibleName = "Preview balance",
        };
        _previewBalance.ValueChanged += (_, _) => RefreshPreview();

        AddPage("Appearance", null,
            _preview,
            _previewBalance,
            Heading("Theme"),
            gallery,
            Row(Caption("HUD shape"), _shapeBox),
            Row(Caption("HUD font"), _fontBox),
            Row(Caption("Opacity"), _opacity, _opacityLabel),
            Heading("Settings window"),
            Row(Caption("Window theme"), _appTheme),
            Heading("ChatMix colors"),
            Row(Caption("Game"), _gameButton, _gameHex, Caption("Chat"), _chatButton, _chatHex),
            Row(swap, defaults));

        // ---- Dial modes ------------------------------------------------------------------
        _savedCycle = config.CycleModes;
        _savedPicker = config.PickerModes;
        var modeList = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 4, 0, 8) };
        CheckBox AddModeBox(Dictionary<DialMode, CheckBox> boxes, List<DialMode>? saved, DialMode mode, string text)
        {
            var box = new ModernCheckBox
            {
                Text = text, AccessibleName = $"{DialModes.Name(mode)}: {text}", AutoSize = true,
                Checked = DialModes.Resolve(saved).Contains(mode), Margin = new Padding(12, 6, 3, 0),
            };
            box.CheckedChanged += (_, _) => RefreshModeBoxes(boxes);
            boxes[mode] = box;
            return box;
        }
        foreach (var mode in DialModes.All)
        {
            modeList.Controls.Add(new Label { Text = DialModes.Name(mode), AutoSize = true, Margin = new Padding(3, 8, 3, 0) });
            modeList.Controls.Add(AddModeBox(_modeBoxes, _savedCycle, mode, "Knob press"));
            modeList.Controls.Add(AddModeBox(_pickerBoxes, _savedPicker, mode, "Mode Picker"));
            var about = Hint(DescribeMode(mode));
            about.Margin = new Padding(3, 0, 3, 4);
            modeList.Controls.Add(about);
            modeList.SetColumnSpan(about, 3);
        }
        _wheelPress = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Anchor = AnchorStyles.Left };
        foreach (var press in WheelPresses) _wheelPress.Items.Add(DescribeWheelPress(press));
        _wheelPress.SelectedIndex = Math.Max(0, Array.IndexOf(WheelPresses, config.WheelPress));
        _idle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Anchor = AnchorStyles.Left };
        // A time hand-set in config.json is listed too, so saving doesn't change it.
        _idleChoices = new[] { 0, 30, 60, 300, 900, 1800, config.MasterAfterIdleSeconds }.Distinct().Order().ToList();
        foreach (int seconds in _idleChoices) _idle.Items.Add(DescribeIdle(seconds));
        _idle.SelectedIndex = _idleChoices.IndexOf(config.MasterAfterIdleSeconds);
        _masterMethod = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Anchor = AnchorStyles.Left };
        foreach (var method in MasterMethods) _masterMethod.Items.Add(DescribeMasterMethod(method));
        _masterMethod.SelectedIndex = Math.Max(0, Array.IndexOf(MasterMethods, config.MasterVolumeMethod));
        AddPage("Dial modes", "Choose what pressing the knob does, and where each mode shows up.",
            Row(Caption("Knob press / Mute key"), _wheelPress),
            Row(Caption("Return to the default mode when idle"), _idle),
            Row(Caption("Master Volume display"), _masterMethod),
            Heading("Show each mode in"),
            modeList,
            Hint("Knob press also covers buttons set to Cycle Dial Mode. Each needs at least one mode. The tray menu always lists every mode."));

        // ---- Dial buttons ----------------------------------------------------------------
        _buttons = config.ButtonBindings.Select(b => new ButtonBinding { Key = b.Key, Action = b.Action, DialOnly = b.DialOnly }).ToList();
        _chords = config.ChordBindings.Select(c => new ChordBinding { KeyA = c.KeyA, KeyB = c.KeyB, Action = c.Action, DialOnly = c.DialOnly }).ToList();
        _buttonRows = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, 6) };
        _assignAction = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Anchor = AnchorStyles.Left };
        foreach (var action in AssignableActions) _assignAction.Items.Add(ButtonBinding.Describe(action));
        _assignAction.SelectedIndex = 0;
        _assignButton = new ModernButton { Text = "Press a button…", AutoSize = true };
        _assignButton.Click += (_, _) => { if (_learning) StopLearning("Cancelled."); else StartLearning(); };
        _assignStatus = new Label { AutoSize = true, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(3, 6, 3, 0) };
        _savedGapMs = config.DialShortcutMaxGapMs;
        _sideButtons = new ModernCheckBox
        {
            Text = "Recognize the D100H's side buttons", AutoSize = true, Checked = _savedGapMs > 0, Margin = new Padding(3, 6, 3, 0),
        };
        var preset = new ModernButton { Text = "Use D100H Preset", AutoSize = true };
        preset.Click += (_, _) =>
        {
            if (_learning) StopLearning("");
            _buttons.Clear();
            _buttons.AddRange(AppConfig.D100HButtons());
            _chords.Clear();
            _sideButtons.Checked = true;
            _assignStatus.Text = "D100H preset loaded. Click Save to keep it.";
            RebuildButtonRows();
        };
        AddPage("Buttons", "Choose what extra keys and buttons do.",
            Heading("Assigned"),
            _buttonRows,
            Heading("Add a button"),
            Row(_assignAction, _assignButton),
            Hint("Pick an action, click \"Press a button…\", then press the key or button."),
            _assignStatus,
            Heading("Ulanzi D100H"),
            Row(preset),
            Hint("Replaces the assignments above with the D100H's side buttons."),
            _sideButtons,
            Hint("They send Ctrl+C, V, Y and Z like a keyboard, so they're told apart by speed. Leave this off for other devices."));

        // ---- Dial range ------------------------------------------------------------------
        _detents = new NumericUpDown { Minimum = 1, Maximum = 200, Width = 70, Anchor = AnchorStyles.Left };
        _detents.Value = Math.Clamp(config.DetentsToFull ?? (int)Math.Round(100.0 / config.Step), 1, 200);
        _detents.ValueChanged += (_, _) => RefreshPerDetent();
        _perDetent = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Tag = Ui.HintTag };

        var detentsRow = Row(
            new Label { Text = "Detents from center to 100%:", AutoSize = true, Anchor = AnchorStyles.Left },
            _detents,
            _perDetent);

        _endToEnd = new ModernRadioButton { Text = "I'll turn from 100% Game all the way to 100% Chat", AutoSize = true, Checked = true };
        _centerToEnd = new ModernRadioButton { Text = "I'll turn from center to one end", AutoSize = true };
        _endToEnd.CheckedChanged += (_, _) => RefreshMeasure();

        _measureButton = new ModernButton { Text = "Measure with the Dial", AutoSize = true, Primary = true };
        _measureButton.Click += (_, _) => { if (_measuring) FinishMeasuring(apply: true); else StartMeasuring(); };
        _cancelMeasureButton = new ModernButton { Text = "Cancel", AutoSize = true, Visible = false };
        _cancelMeasureButton.Click += (_, _) => FinishMeasuring(apply: false);

        _measureStatus = new Label { AutoSize = true, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(3, 6, 3, 0) };

        AddPage("Dial range", "Set how far the dial turns to go from the middle to fully Game or fully Chat.",
            detentsRow,
            Heading("Measure it instead"),
            _endToEnd,
            _centerToEnd,
            Row(_measureButton, _cancelMeasureButton),
            _measureStatus);

        // ---- Discord ---------------------------------------------------------------------
        _discord = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Anchor = AnchorStyles.Left, AccessibleName = "Discord message sounds",
        };
        // A level hand-set in config.json is listed too, so saving doesn't change it.
        _discordChoices = new[] { 100, 75, 50, 30, 15, 0, config.DiscordBackgroundVolume }.Distinct().OrderDescending().ToList();
        foreach (int percent in _discordChoices) _discord.Items.Add(DescribeDiscord(percent));
        _discord.SelectedIndex = _discordChoices.IndexOf(config.DiscordBackgroundVolume);
        AddPage("Discord", "Make Discord's message sounds softer while you're in another app.",
            Row(Caption("Message sounds in the background"), _discord),
            Hint("They go back to normal when you switch to Discord. Its other sounds, like the incoming call ring, get softer too. Voice chat doesn't."));

        // ---- Buttons ---------------------------------------------------------------------
        var saveButton = new ModernButton { Text = "Save", AutoSize = true, MinimumSize = new Size(88, 0), Primary = true };
        saveButton.Click += (_, _) => SaveAndClose();
        var cancelButton = new ModernButton { Text = "Cancel", AutoSize = true, MinimumSize = new Size(88, 0) };
        // The window isn't modal, so a DialogResult alone wouldn't close it. Esc clicks this button too.
        cancelButton.Click += (_, _) => Close();
        var buttons = new FlowLayoutPanel
        {
            Height = 56, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom,
            Padding = new Padding(12, 10, 12, 10), WrapContents = false, Tag = Ui.SurfaceTag,
        };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(saveButton);
        AcceptButton = saveButton;
        CancelButton = cancelButton;

        // Docking runs from the last control to the first, so the page area (Fill) goes in first.
        Controls.Add(_pageHost);
        Controls.Add(_nav);
        Controls.Add(buttons);
        ResumeLayout(performLayout: false);
        PerformAutoScale();

        Ui.Apply(this);
        Ui.Changed += OnUiThemeChanged;

        _hook.MeasureInput += OnMeasureInput;

        RefreshColors();
        RefreshPerDetent();
        RefreshMeasure();
        RefreshModeBoxes(_modeBoxes);
        RefreshModeBoxes(_pickerBoxes);
        RebuildButtonRows();
        ((ModernNavButton)_nav.Controls[0]).Checked = true;
        ActiveControl = _nav.Controls[0];
    }

    private void OnUiThemeChanged()
    {
        if (IsDisposed) return;
        SuspendLayout();
        Ui.Apply(this);
        ResumeLayout(performLayout: true);
        RefreshColors();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Ui.StyleWindow(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        if (Height > area.Height) Height = area.Height;
        if (Top < area.Top || Bottom > area.Bottom) Top = area.Top + (area.Height - Height) / 2;
    }

    // ---- Pages -----------------------------------------------------------------------------

    /// <summary>Adds a page and its sidebar entry. The page scrolls when its content is taller than the window.</summary>
    private void AddPage(string title, string? intro, params Control[] content)
    {
        var body = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top, Margin = new Padding(0) };
        body.Controls.Add(new Label
        {
            Text = title, AutoSize = true, Font = Ui.Title(20f), Margin = new Padding(0, 0, 0, 8),
        });
        if (intro is not null)
        {
            var lead = Hint(intro);
            lead.Margin = new Padding(3, 0, 3, 10);
            body.Controls.Add(lead);
        }
        foreach (var c in content) body.Controls.Add(c);

        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(28, 18, 16, 8), Visible = false };
        page.Controls.Add(body);
        _pageHost.Controls.Add(page);

        var nav = new ModernNavButton { Text = title };
        nav.CheckedChanged += (_, _) =>
        {
            page.Visible = nav.Checked;
            if (nav.Checked) return;
            // Both modes swallow dial input, so don't leave one running on a page that's no longer visible.
            if (_learning) StopLearning("Cancelled.");
            FinishMeasuring(apply: false);
        };
        _nav.Controls.Add(nav);
    }

    private static string DescribeMode(DialMode mode) => mode switch
    {
        DialMode.ChatMix => "Balances game audio against voice chat.",
        DialMode.Master => "Changes the Windows volume.",
        DialMode.Mic => "Changes the default microphone's level.",
        DialMode.Media => "Seeks back and forward in the current player.",
        DialMode.App => "Changes only the volume of the app in front.",
        DialMode.Output => "Switches Windows between your speakers, headphones and other outputs.",
        DialMode.GrooveBox => "Works the squelch pad and patterns in Four on the Floor while it's in front. Off unless you tick it.",
        DialMode.Statsquatch => "Steps panel 2 of the Statsquatch strip through its screens. Off unless you tick it.",
        _ => "",
    };

    private static readonly WheelPressAction[] WheelPresses = Enum.GetValues<WheelPressAction>();

    private static string DescribeWheelPress(WheelPressAction press) => press switch
    {
        WheelPressAction.CycleMode => "Switches modes",
        WheelPressAction.ResetBalance => "Resets ChatMix to center",
        WheelPressAction.PassThrough => "Mutes Windows as usual",
        _ => press.ToString(),
    };

    private static string DescribeDiscord(int percent) => percent switch
    {
        100 => "Normal volume",
        0 => "Silent",
        _ => $"{percent}% volume",
    };

    private static readonly MasterVolumeMethod[] MasterMethods = Enum.GetValues<MasterVolumeMethod>();

    private static string DescribeMasterMethod(MasterVolumeMethod method) => method switch
    {
        MasterVolumeMethod.PassThrough => "Windows volume display",
        MasterVolumeMethod.Direct => "This app's HUD, with your theme",
        _ => method.ToString(),
    };

    private static string DescribeIdle(int seconds) => seconds switch
    {
        0 => "Never",
        60 => "After 1 minute",
        _ when seconds % 60 == 0 => $"After {seconds / 60} minutes",
        _ => $"After {seconds} seconds",
    };

    // ---- Dial buttons ----------------------------------------------------------------------

    private int ChosenGapMs => !_sideButtons.Checked ? 0 : _savedGapMs > 0 ? _savedGapMs : AppConfig.D100HShortcutGapMs;

    private static readonly ButtonAction[] AssignableActions =
        Enum.GetValues<ButtonAction>().Where(a => a != ButtonAction.ToggleMode).ToArray();

    private void RebuildButtonRows()
    {
        _buttonRows.SuspendLayout();
        foreach (Control c in _buttonRows.Controls.Cast<Control>().ToList()) { _buttonRows.Controls.Remove(c); c.Dispose(); }
        _buttonRows.RowStyles.Clear();
        _buttonRows.RowCount = 0;

        if (_buttons.Count == 0 && _chords.Count == 0)
            _buttonRows.Controls.Add(new Label { Text = "(no buttons assigned)", AutoSize = true, Tag = Ui.HintTag }, 0, 0);

        foreach (var binding in _buttons.ToList())
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = LogicalToDeviceUnits(230) };
            foreach (var action in AssignableActions) combo.Items.Add(ButtonBinding.Describe(action));
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(AssignableActions, binding.Action == ButtonAction.ToggleMode ? ButtonAction.CycleMode : binding.Action));
            combo.SelectedIndexChanged += (_, _) => binding.Action = AssignableActions[combo.SelectedIndex];
            var remove = new ModernButton { Text = "Remove", AutoSize = true };
            remove.Click += (_, _) => { _buttons.Remove(binding); RebuildButtonRows(); };
            AddButtonRow($"{binding.Key}{(binding.DialOnly ? "" : "  (keyboard too)")}", combo, remove);
        }
        foreach (var chord in _chords.ToList())
        {
            var label = new Label { Text = ButtonBinding.Describe(chord.Action), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
            var remove = new ModernButton { Text = "Remove", AutoSize = true };
            remove.Click += (_, _) => { _chords.Remove(chord); RebuildButtonRows(); };
            AddButtonRow($"{chord.KeyA} + {chord.KeyB}", label, remove);
        }
        Ui.Apply(_buttonRows);
        _buttonRows.ResumeLayout();
    }

    private void AddButtonRow(string key, Control action, Control remove)
    {
        int row = _buttonRows.RowCount++;
        _buttonRows.Controls.Add(new Label { Text = key, AutoSize = true, Anchor = AnchorStyles.Left, MinimumSize = new Size(LogicalToDeviceUnits(110), 0), Margin = new Padding(3, 6, 3, 3) }, 0, row);
        _buttonRows.Controls.Add(action, 1, row);
        _buttonRows.Controls.Add(remove, 2, row);
    }

    private void StartLearning()
    {
        _learning = true;
        _assignButton.Text = "Cancel";
        _assignStatus.Text = "Press the key or button now (Esc to cancel)…";
        _hook.DialShortcutMaxGapMs = (uint)ChosenGapMs; // try the unsaved choice while assigning
        _hook.BeginLearn(OnLearned);
    }

    private void StopLearning(string status)
    {
        if (_learning) EndLearn();
        _assignButton.Text = "Press a button…";
        _assignStatus.Text = status;
    }

    private void EndLearn()
    {
        _hook.CancelLearn();
        _hook.DialShortcutMaxGapMs = (uint)_savedGapMs;
        _learning = false;
    }

    private void OnLearned(string? spec, bool dialOnly)
    {
        if (!_learning || IsDisposed) return;
        EndLearn();
        _assignButton.Text = "Press a button…";
        if (spec is null) { _assignStatus.Text = "Cancelled."; return; }
        if (!dialOnly && KeySpec.IsShortcut(spec))
        {
            _assignStatus.Text = $"{spec} is a keyboard shortcut; assigning it would break it everywhere. For a D100H side button, turn on the option below first.";
            return;
        }
        var action = AssignableActions[Math.Max(0, _assignAction.SelectedIndex)];
        _buttons.RemoveAll(b => b.DialOnly == dialOnly && string.Equals(b.Key, spec, StringComparison.OrdinalIgnoreCase));
        _buttons.Add(new ButtonBinding { Key = spec, Action = action, DialOnly = dialOnly });
        _assignStatus.Text = $"{spec} → {ButtonBinding.Describe(action)}. Click Save to keep it.";
        RebuildButtonRows();
    }

    // ---- Dial modes ------------------------------------------------------------------------

    /// <summary>Locks the last ticked mode so the list can never be left empty.</summary>
    private static void RefreshModeBoxes(Dictionary<DialMode, CheckBox> boxes)
    {
        int on = boxes.Values.Count(b => b.Checked);
        foreach (var box in boxes.Values) box.Enabled = !(on == 1 && box.Checked);
    }

    /// <summary>
    /// The ticked modes, keeping any order hand-set in config.json (newly ticked modes go at the end).
    /// null when exactly the default modes are ticked in the default order, so future modes join automatically.
    /// </summary>
    private static List<DialMode>? ChosenModes(Dictionary<DialMode, CheckBox> boxes, List<DialMode>? saved)
    {
        var on = DialModes.All.Where(m => boxes[m].Checked).ToHashSet();
        var order = (saved ?? new List<DialMode>()).Where(on.Contains).ToList();
        order.AddRange(DialModes.All.Where(m => on.Contains(m) && !order.Contains(m)));
        return order.SequenceEqual(DialModes.Default) ? null : order;
    }

    // ---- Colors --------------------------------------------------------------------------

    private void PickColor(bool isGame)
    {
        using var dialog = new ColorDialog { Color = isGame ? Game : Chat, FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var picked = Color.FromArgb(255, dialog.Color);
        if (isGame) _game = picked; else _chat = picked;
        RefreshColors();
    }

    private void RefreshColors()
    {
        _gameButton.Swatch = Game;
        _chatButton.Swatch = Chat;
        _gameButton.Invalidate();
        _chatButton.Invalidate();
        _gameHex.Text = ColorText.Format(Game) + (_game is null ? " (theme)" : "");
        _chatHex.Text = ColorText.Format(Chat) + (_chat is null ? " (theme)" : "");
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        _preview.Balance = _previewBalance.Value;
        _preview.GameColor = Game;
        _preview.ChatColor = Chat;
        _opacityLabel.Text = $"{_opacity.Value}%";
        var look = _theme.WithShape(_shape).WithFont(_font).WithOpacity(_opacity.Value);
        _preview.Theme = look;
        _preview.Invalidate();
        foreach (var tile in _themeTiles) tile.SetLook(_shape, _font, _game, _chat);
        _previewTheme(look, Game, Chat);
    }

    // ---- Dial range ------------------------------------------------------------------------

    private void RefreshPerDetent()
    {
        double per = 100.0 / (double)_detents.Value;
        _perDetent.Text = $"= {per:0.##}% per detent";
    }

    private void StartMeasuring()
    {
        _measuring = true;
        _position = _min = _max = 0;
        _hook.Measuring = true;
        _measureButton.Text = "Done";
        _cancelMeasureButton.Visible = true;
        _endToEnd.Enabled = _centerToEnd.Enabled = false;
        RefreshMeasure();
    }

    private void OnMeasureInput(int signal)
    {
        if (!_measuring) return;
        if (signal == 0)
        {
            FinishMeasuring(apply: true); // wheel press = Done
            return;
        }
        _position += signal;
        _min = Math.Min(_min, _position);
        _max = Math.Max(_max, _position);
        RefreshMeasure();
    }

    private int MeasuredDetents()
    {
        int span = _max - _min;
        return _endToEnd.Checked ? (int)Math.Round(span / 2.0, MidpointRounding.AwayFromZero) : span;
    }

    private void FinishMeasuring(bool apply)
    {
        if (!_measuring) return;
        _measuring = false;
        _hook.Measuring = false;
        _measureButton.Text = "Measure with the Dial";
        _cancelMeasureButton.Visible = false;
        _endToEnd.Enabled = _centerToEnd.Enabled = true;

        int detents = MeasuredDetents();
        if (apply && detents >= 1)
        {
            _detents.Value = Math.Clamp(detents, 1, 200);
            _measureStatus.Text = $"Measured {detents} detent{(detents == 1 ? "" : "s")} from center to 100%. Click Save to keep it.";
        }
        else
        {
            _measureStatus.Text = apply ? "No turns counted, so nothing changed." : "Measuring cancelled.";
        }
    }

    private void RefreshMeasure()
    {
        if (!_measuring)
        {
            if (string.IsNullOrEmpty(_measureStatus.Text))
                _measureStatus.Text = "Click Measure, then turn the dial. The dial won't change any volume while measuring.";
            return;
        }

        string how = _endToEnd.Checked
            ? "Turn the dial from where you want 100% Game to where you want 100% Chat."
            : "Turn the dial from center to where you want 100%.";
        int span = _max - _min;
        string count = span == 0 ? "No turns counted yet."
            : _endToEnd.Checked ? $"Counted {span} detents end to end  →  {MeasuredDetents()} from center to 100%."
            : $"Counted {span} detents  →  {span} from center to 100%.";
        _measureStatus.Text = $"{how} Press the knob or click Done when you're there.\n{count}";
    }

    // ---- Save / close ----------------------------------------------------------------------

    private void SaveAndClose()
    {
        if (_measuring) FinishMeasuring(apply: true);
        StopLearning("");
        _save(new SettingsResult(_game, _chat, (int)_detents.Value, _theme, _shape, ChosenModes(_modeBoxes, _savedCycle), ChosenModes(_pickerBoxes, _savedPicker), _buttons, _chords, _opacity.Value,
            WheelPresses[Math.Max(0, _wheelPress.SelectedIndex)], ChosenGapMs, (AppThemeMode)Math.Max(0, _appTheme.SelectedIndex),
            _idleChoices[Math.Max(0, _idle.SelectedIndex)], _font,
            _discordChoices[Math.Max(0, _discord.SelectedIndex)], MasterMethods[Math.Max(0, _masterMethod.SelectedIndex)]));
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Ui.Changed -= OnUiThemeChanged;
        _hook.MeasureInput -= OnMeasureInput;
        _hook.Measuring = false;
        if (_learning) EndLearn();
        base.OnFormClosed(e);
    }

    // ---- Layout helpers ----------------------------------------------------------------------

    private static Label Heading(string text) => new()
    {
        Text = text, AutoSize = true, Font = Ui.Strong(10.5f), Margin = new Padding(0, 16, 3, 6),
    };

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Left };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static Label Hint(string text) => new()
    {
        Text = text, AutoSize = true, Tag = Ui.HintTag, MaximumSize = new Size(TextWidth, 0),
    };

    private static ModernButton SwatchButton() => new()
    {
        Size = new Size(44, 26), Anchor = AnchorStyles.Left, Text = "", Swatch = Color.Gray,
    };

    /// <summary>Draws the real HUD pill so the colors can be judged as they'll appear.</summary>
    private sealed class PreviewPanel : Panel
    {
        public int Balance { get; set; }
        public Color GameColor { get; set; }
        public Color ChatColor { get; set; }
        public HudTheme Theme { get; set; } = HudTheme.Dark;

        private const int LogicalPanelHeight = 88;
        private const float HudScale = 0.98f; // leaves a margin around the HUD

        public PreviewPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Size = new Size(TextWidth, LogicalPanelHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            float s = HudScale * Height / LogicalPanelHeight; // the panel itself is dpi-scaled
            var size = new Size((int)Math.Round(HudOverlay.LogicalHudWidth * s), (int)Math.Round(HudOverlay.LogicalHudHeight * s));
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Ui.P.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Ui.RoundRect(new RectangleF(0, 0, Width - 1, Height - 1), 10 * Height / (float)LogicalPanelHeight))
            using (var backdrop = new SolidBrush(Color.FromArgb(58, 62, 70)))
                g.FillPath(backdrop, path);
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var state = g.Save();
            g.TranslateTransform((Width - size.Width) / 2f, (Height - size.Height) / 2f);
            HudOverlay.DrawBalance(g, s, size, Balance, GameColor, ChatColor, Theme, HudOverlay.BalanceZoom);
            g.Restore(state);
        }
    }

    /// <summary>One theme in the gallery: a narrow version of the real HUD above the theme's name.</summary>
    private sealed class ThemeTile : RadioButton
    {
        private const int LogicalTileWidth = 172;
        private const float HudScale = 0.47f;
        private const int HudLogicalHeight = 64;
        private const int HudLogicalWidth = 345; // narrower than the real HUD: shortens the track, keeps the text readable

        private HudShape _shape;
        private string _font = HudFonts.ThemeDefault;
        private Color? _game, _chat;

        public HudTheme HudTheme { get; }

        public ThemeTile(HudTheme theme)
        {
            HudTheme = theme;
            Text = theme.Name;
            AutoSize = false;
            Size = new Size(LogicalTileWidth, 64);
            Margin = new Padding(3, 0, 4, 6);
            Cursor = Cursors.Hand;
        }

        /// <summary>The shape, font and any colors the user picked, so each tile shows what choosing it would give.</summary>
        public void SetLook(HudShape shape, string font, Color? game, Color? chat)
        {
            if (_shape == shape && _font == font && _game == game && _chat == chat) return;
            (_shape, _font, _game, _chat) = (shape, font, game, chat);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float dpi = Width / (float)LogicalTileWidth;
            int nameHeight = (int)Math.Round(20 * dpi);
            bool hover = ClientRectangle.Contains(PointToClient(MousePosition));

            var p = Ui.P;
            g.Clear(Parent?.BackColor ?? p.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float radius = 8 * dpi;
            using var outline = Ui.RoundRect(new RectangleF(0, 0, Width - 1, Height - 1), radius);
            var clipState = g.Save();
            g.SetClip(outline, CombineMode.Replace);
            using (var surface = new SolidBrush(p.Control)) g.FillRectangle(surface, 0, 0, Width, Height);
            using (var backdrop = new SolidBrush(Color.FromArgb(58, 62, 70)))
                g.FillRectangle(backdrop, 0, 0, Width, Height - nameHeight);
            g.Restore(clipState);

            float s = HudScale * dpi;
            var size = new Size((int)Math.Round(HudLogicalWidth * s), (int)Math.Round(HudLogicalHeight * s));
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.TranslateTransform((Width - size.Width) / 2f, (Height - nameHeight - size.Height) / 2f);
            HudOverlay.DrawBalance(g, s, size, -40, _game ?? HudTheme.DefaultGame, _chat ?? HudTheme.DefaultChat, HudTheme.WithShape(_shape).WithFont(_font));
            g.Restore(state);

            var name = new Rectangle(0, Height - nameHeight, Width, nameHeight);
            TextRenderer.DrawText(g, Text, Font, name, Checked ? p.Accent : p.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);

            float line = Checked ? Math.Max(2f, 2f * dpi) : 1f;
            using var border = new Pen(Checked ? p.Accent : hover ? p.Subtext : p.Border, line);
            g.DrawPath(border, outline);
            if (Focused && ShowFocusCues)
            {
                using var ring = new Pen(p.Accent, 1.5f) { DashStyle = DashStyle.Dot };
                g.DrawPath(ring, outline);
            }
        }
    }
}
