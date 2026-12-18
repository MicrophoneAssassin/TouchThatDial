using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace TouchThatDial;

/// <summary>The settings chosen in the Settings window. A null color means "use the theme's".</summary>
/// <param name="CycleModes">Modes the switcher button steps through, in order; null = every mode.</param>
internal sealed record SettingsResult(Color? GameColor, Color? ChatColor, int DetentsToFull, HudTheme Theme, HudShape Shape,
    List<DialMode>? CycleModes, List<ButtonBinding> Buttons, List<ChordBinding> Chords);

/// <summary>
/// Settings window: the HUD / tray theme, the two ChatMix colors (with a live HUD preview) and how many dial detents it takes
/// to reach 100% Game or 100% Chat, typed in or measured by turning the dial.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly KeyboardHook _hook;
    private readonly Action<SettingsResult> _save;
    private readonly Action<HudTheme, Color, Color> _previewTheme;

    private HudTheme _theme;
    private HudShape _shape;
    private Color? _game; // null = the theme's own color
    private Color? _chat;

    private Color Game => _game ?? _theme.DefaultGame;
    private Color Chat => _chat ?? _theme.DefaultChat;

    private readonly ComboBox _themeBox;
    private readonly ComboBox _shapeBox;

    private readonly Button _gameButton;
    private readonly Button _chatButton;
    private readonly Label _gameHex;
    private readonly Label _chatHex;
    private readonly PreviewPanel _preview;
    private readonly TrackBar _previewBalance;

    private readonly Dictionary<DialMode, CheckBox> _modeBoxes = new();
    private readonly List<DialMode>? _savedCycle;

    private readonly List<ButtonBinding> _buttons;
    private readonly List<ChordBinding> _chords;
    private readonly TableLayoutPanel _buttonRows;
    private readonly ComboBox _assignAction;
    private readonly Button _assignButton;
    private readonly Label _assignStatus;
    private bool _learning;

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
        _game = HudTheme.IsDefaultColor(config.GameColor, AppConfig.DefaultGameColor) ? null : ColorText.Parse(config.GameColor, AppConfig.DefaultGameColor);
        _chat = HudTheme.IsDefaultColor(config.ChatColor, AppConfig.DefaultChatColor) ? null : ColorText.Parse(config.ChatColor, AppConfig.DefaultChatColor);

        Text = "Touch That Dial — Settings";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        try { Icon = TrayIconRenderer.Create(0, bypassed: false, masterMode: false); } catch { /* cosmetic */ }

        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };

        // ---- Theme -----------------------------------------------------------------------
        var themeGroup = NewGroup("Theme");
        _themeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Anchor = AnchorStyles.Left };
        foreach (var t in HudTheme.All) _themeBox.Items.Add(t);
        _themeBox.SelectedItem = _theme;
        _themeBox.SelectedIndexChanged += (_, _) =>
        {
            if (_themeBox.SelectedItem is HudTheme t) { _theme = t; RefreshColors(); }
        };
        _shapeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Anchor = AnchorStyles.Left };
        foreach (var shape in HudShapes.All) _shapeBox.Items.Add(HudShapes.Name(shape));
        _shapeBox.SelectedIndex = Math.Max(0, HudShapes.All.ToList().IndexOf(_shape));
        _shapeBox.SelectedIndexChanged += (_, _) =>
        {
            if (_shapeBox.SelectedIndex >= 0) { _shape = HudShapes.All[_shapeBox.SelectedIndex]; RefreshPreview(); }
        };
        themeGroup.Controls.Add(Stack(
            Row(new Label { Text = "HUD and tray icon:", AutoSize = true, Anchor = AnchorStyles.Left }, _themeBox,
                new Label { Text = "HUD shape:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 0, 3, 0) }, _shapeBox),
            Hint("Colors you pick below always win over the theme's own Game / Chat colors.")));

        // ---- Dial modes ------------------------------------------------------------------
        _savedCycle = config.CycleModes;
        var modesGroup = NewGroup("Dial modes");
        var modeGrid = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0) };
        var included = config.CycleModes is { Count: > 0 } list ? list : DialModes.All;
        foreach (var mode in DialModes.All)
        {
            var box = new CheckBox
            {
                Text = DialModes.Name(mode), AutoSize = true, Checked = included.Contains(mode),
                Margin = new Padding(3, 3, 18, 3),
            };
            box.CheckedChanged += (_, _) => RefreshModeBoxes();
            _modeBoxes[mode] = box;
            modeGrid.Controls.Add(box);
        }
        modesGroup.Controls.Add(Stack(
            new Label { Text = "Include in the mode switcher button:", AutoSize = true, Anchor = AnchorStyles.Left },
            modeGrid,
            Hint("At least one mode stays on. The Mode Picker (hold + turn) and the tray menu still list every mode. With all modes on, modes added in later versions join too.")));

        // ---- Dial buttons ----------------------------------------------------------------
        _buttons = config.ButtonBindings.Select(b => new ButtonBinding { Key = b.Key, Action = b.Action, DialOnly = b.DialOnly }).ToList();
        _chords = config.ChordBindings.Select(c => new ChordBinding { KeyA = c.KeyA, KeyB = c.KeyB, Action = c.Action, DialOnly = c.DialOnly }).ToList();
        var buttonsGroup = NewGroup("Dial buttons");
        _buttonRows = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, 6) };
        _assignAction = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, Anchor = AnchorStyles.Left };
        foreach (var action in AssignableActions) _assignAction.Items.Add(ButtonBinding.Describe(action));
        _assignAction.SelectedIndex = 0;
        _assignButton = new Button { Text = "Press a button…", AutoSize = true };
        _assignButton.Click += (_, _) => { if (_learning) StopLearning("Cancelled."); else StartLearning(); };
        _assignStatus = new Label { AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(3, 6, 3, 0) };
        buttonsGroup.Controls.Add(Stack(
            _buttonRows,
            Row(new Label { Text = "Assign:", AutoSize = true, Anchor = AnchorStyles.Left }, _assignAction, _assignButton),
            _assignStatus,
            Hint("Pick what the button should do, click \"Press a button…\", then press it on the dial. Esc cancels. Removing a row or changing its action takes effect on Save.")));

        // ---- Colors ----------------------------------------------------------------------
        var colors = NewGroup("ChatMix colors");
        var colorGrid = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Margin = new Padding(0) };

        _gameButton = SwatchButton();
        _gameButton.Click += (_, _) => PickColor(isGame: true);
        _gameHex = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 0, 18, 0) };
        _chatButton = SwatchButton();
        _chatButton.Click += (_, _) => PickColor(isGame: false);
        _chatHex = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(6, 0, 0, 0) };

        colorGrid.Controls.Add(new Label { Text = "Game:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        colorGrid.Controls.Add(Row(_gameButton, _gameHex), 1, 0);
        colorGrid.Controls.Add(new Label { Text = "Chat:", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 0);
        colorGrid.Controls.Add(Row(_chatButton, _chatHex), 3, 0);

        var swap = new Button { Text = "Swap", AutoSize = true };
        swap.Click += (_, _) => { (_game, _chat) = (Chat, Game); RefreshColors(); };
        var defaults = new Button { Text = "Theme Colors", AutoSize = true };
        defaults.Click += (_, _) =>
        {
            _game = null;
            _chat = null;
            RefreshColors();
        };

        _preview = new PreviewPanel { Margin = new Padding(0, 10, 0, 4) };
        _previewBalance = new TrackBar
        {
            Minimum = ChatMix.Min, Maximum = ChatMix.Max, Value = -40, TickFrequency = 25,
            SmallChange = 5, LargeChange = 25, AutoSize = false, Height = 30, Dock = DockStyle.Fill,
        };
        _previewBalance.ValueChanged += (_, _) => RefreshPreview();

        var colorsBody = Stack(
            colorGrid,
            Row(swap, defaults),
            _preview,
            _previewBalance,
            Hint("Drag the slider to preview both sides."));
        colors.Controls.Add(colorsBody);

        // ---- Dial range ------------------------------------------------------------------
        var range = NewGroup("Dial range");

        _detents = new NumericUpDown { Minimum = 1, Maximum = 200, Width = 70, Anchor = AnchorStyles.Left };
        _detents.Value = Math.Clamp(config.DetentsToFull ?? (int)Math.Round(100.0 / config.Step), 1, 200);
        _detents.ValueChanged += (_, _) => RefreshPerDetent();
        _perDetent = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };

        var detentsRow = Row(
            new Label { Text = "Detents from center to 100%:", AutoSize = true, Anchor = AnchorStyles.Left },
            _detents,
            _perDetent);

        _endToEnd = new RadioButton { Text = "I'll turn from 100% Game all the way to 100% Chat", AutoSize = true, Checked = true };
        _centerToEnd = new RadioButton { Text = "I'll turn from center to one end", AutoSize = true };
        _endToEnd.CheckedChanged += (_, _) => RefreshMeasure();

        _measureButton = new Button { Text = "Measure with the Dial", AutoSize = true };
        _measureButton.Click += (_, _) => { if (_measuring) FinishMeasuring(apply: true); else StartMeasuring(); };
        _cancelMeasureButton = new Button { Text = "Cancel", AutoSize = true, Visible = false };
        _cancelMeasureButton.Click += (_, _) => FinishMeasuring(apply: false);

        _measureStatus = new Label { AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(3, 6, 3, 0) };

        var rangeBody = Stack(
            detentsRow,
            Hint("How far the dial turns to go from the middle to fully Game or fully Chat."),
            Spacer(),
            _endToEnd,
            _centerToEnd,
            Row(_measureButton, _cancelMeasureButton),
            _measureStatus);
        range.Controls.Add(rangeBody);

        // ---- Buttons ---------------------------------------------------------------------
        var saveButton = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(80, 0) };
        saveButton.Click += (_, _) => SaveAndClose();
        var cancelButton = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(80, 0), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0), WrapContents = false,
        };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(saveButton);
        AcceptButton = saveButton;
        CancelButton = cancelButton;

        root.Controls.Add(themeGroup);
        root.Controls.Add(modesGroup);
        root.Controls.Add(buttonsGroup);
        root.Controls.Add(colors);
        root.Controls.Add(range);
        root.Controls.Add(buttons);
        Controls.Add(root);

        _hook.MeasureInput += OnMeasureInput;

        RefreshColors();
        RefreshPerDetent();
        RefreshMeasure();
        RefreshModeBoxes();
        RebuildButtonRows();
    }

    // ---- Dial buttons ----------------------------------------------------------------------

    private static readonly ButtonAction[] AssignableActions =
        Enum.GetValues<ButtonAction>().Where(a => a != ButtonAction.ToggleMode).ToArray();

    private void RebuildButtonRows()
    {
        _buttonRows.SuspendLayout();
        foreach (Control c in _buttonRows.Controls.Cast<Control>().ToList()) { _buttonRows.Controls.Remove(c); c.Dispose(); }
        _buttonRows.RowStyles.Clear();
        _buttonRows.RowCount = 0;

        if (_buttons.Count == 0 && _chords.Count == 0)
            _buttonRows.Controls.Add(new Label { Text = "(no buttons assigned)", AutoSize = true, ForeColor = SystemColors.GrayText }, 0, 0);

        foreach (var binding in _buttons.ToList())
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
            foreach (var action in AssignableActions) combo.Items.Add(ButtonBinding.Describe(action));
            combo.SelectedIndex = Math.Max(0, Array.IndexOf(AssignableActions, binding.Action == ButtonAction.ToggleMode ? ButtonAction.CycleMode : binding.Action));
            combo.SelectedIndexChanged += (_, _) => binding.Action = AssignableActions[combo.SelectedIndex];
            var remove = new Button { Text = "Remove", AutoSize = true };
            remove.Click += (_, _) => { _buttons.Remove(binding); RebuildButtonRows(); };
            AddButtonRow($"{binding.Key}{(binding.DialOnly ? "" : "  (keyboard too)")}", combo, remove);
        }
        foreach (var chord in _chords.ToList())
        {
            var label = new Label { Text = ButtonBinding.Describe(chord.Action), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
            var remove = new Button { Text = "Remove", AutoSize = true };
            remove.Click += (_, _) => { _chords.Remove(chord); RebuildButtonRows(); };
            AddButtonRow($"{chord.KeyA} + {chord.KeyB}", label, remove);
        }
        _buttonRows.ResumeLayout();
    }

    private void AddButtonRow(string key, Control action, Button remove)
    {
        int row = _buttonRows.RowCount++;
        _buttonRows.Controls.Add(new Label { Text = key, AutoSize = true, Anchor = AnchorStyles.Left, MinimumSize = new Size(110, 0), Margin = new Padding(3, 6, 3, 3) }, 0, row);
        _buttonRows.Controls.Add(action, 1, row);
        _buttonRows.Controls.Add(remove, 2, row);
    }

    private void StartLearning()
    {
        _learning = true;
        _assignButton.Text = "Cancel";
        _assignStatus.Text = "Press the button on the dial now (Esc to cancel)…";
        _hook.BeginLearn(OnLearned);
    }

    private void StopLearning(string status)
    {
        if (_learning) _hook.CancelLearn();
        _learning = false;
        _assignButton.Text = "Press a button…";
        _assignStatus.Text = status;
    }

    private void OnLearned(string? spec, bool dialOnly)
    {
        if (!_learning || IsDisposed) return;
        _learning = false;
        _assignButton.Text = "Press a button…";
        if (spec is null) { _assignStatus.Text = "Cancelled."; return; }
        if (!dialOnly && KeySpec.TryParse(spec, out uint mods, out _)
            && (mods & (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_WIN)) != 0)
        {
            _assignStatus.Text = $"{spec} came from a keyboard, not the dial; assigning it would break it everywhere.";
            return;
        }
        var action = AssignableActions[Math.Max(0, _assignAction.SelectedIndex)];
        _buttons.RemoveAll(b => b.DialOnly == dialOnly && string.Equals(b.Key, spec, StringComparison.OrdinalIgnoreCase));
        _buttons.Add(new ButtonBinding { Key = spec, Action = action, DialOnly = dialOnly });
        _assignStatus.Text = $"{spec} → {ButtonBinding.Describe(action)}. Click Save to keep it.";
        RebuildButtonRows();
    }

    // ---- Dial modes ------------------------------------------------------------------------

    /// <summary>Locks the last ticked mode so the switcher can never be left empty.</summary>
    private void RefreshModeBoxes()
    {
        var on = _modeBoxes.Values.Where(b => b.Checked).ToList();
        foreach (var box in _modeBoxes.Values) box.Enabled = !(on.Count == 1 && box.Checked);
    }

    /// <summary>
    /// The ticked modes, keeping any order hand-set in config.json (newly ticked modes go at the end).
    /// null when every mode is ticked in the default order, so future modes join automatically.
    /// </summary>
    private List<DialMode>? ChosenCycle()
    {
        var on = DialModes.All.Where(m => _modeBoxes[m].Checked).ToHashSet();
        var order = (_savedCycle ?? new List<DialMode>()).Where(on.Contains).ToList();
        order.AddRange(DialModes.All.Where(m => on.Contains(m) && !order.Contains(m)));
        return order.SequenceEqual(DialModes.All) ? null : order;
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
        _gameButton.BackColor = Game;
        _chatButton.BackColor = Chat;
        _gameHex.Text = ColorText.Format(Game) + (_game is null ? " (theme)" : "");
        _chatHex.Text = ColorText.Format(Chat) + (_chat is null ? " (theme)" : "");
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        _preview.Balance = _previewBalance.Value;
        _preview.GameColor = Game;
        _preview.ChatColor = Chat;
        _preview.Theme = _theme.WithShape(_shape);
        _preview.Invalidate();
        _previewTheme(_theme.WithShape(_shape), Game, Chat);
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
        _measureStatus.Text = $"{how} Press the wheel or click Done when you're there.\n{count}";
    }

    // ---- Save / close ----------------------------------------------------------------------

    private void SaveAndClose()
    {
        if (_measuring) FinishMeasuring(apply: true);
        StopLearning("");
        _save(new SettingsResult(_game, _chat, (int)_detents.Value, _theme, _shape, ChosenCycle(), _buttons, _chords));
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _hook.MeasureInput -= OnMeasureInput;
        _hook.Measuring = false;
        if (_learning) { _hook.CancelLearn(); _learning = false; }
        base.OnFormClosed(e);
    }

    // ---- Layout helpers ----------------------------------------------------------------------

    private static GroupBox NewGroup(string text) => new()
    {
        Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
        Padding = new Padding(10, 6, 10, 10), Margin = new Padding(0, 0, 0, 10),
    };

    private static TableLayoutPanel Stack(params Control[] controls)
    {
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill, Margin = new Padding(0) };
        foreach (var c in controls) panel.Controls.Add(c);
        return panel;
    }

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Left };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static Label Hint(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(440, 0),
    };

    private static Control Spacer() => new Panel { Height = 6, Width = 1, Margin = new Padding(0) };

    private static Button SwatchButton() => new()
    {
        Size = new Size(56, 26), FlatStyle = FlatStyle.Flat, Text = "", Cursor = Cursors.Hand,
        FlatAppearance = { BorderColor = Color.FromArgb(90, 90, 90) },
    };

    /// <summary>Draws the real HUD pill so the colors can be judged as they'll appear.</summary>
    private sealed class PreviewPanel : Panel
    {
        public int Balance { get; set; }
        public Color GameColor { get; set; }
        public Color ChatColor { get; set; }
        public HudTheme Theme { get; set; } = HudTheme.Dark;

        public PreviewPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Size = new Size(HudOverlay.LogicalHudWidth + 20, HudOverlay.LogicalHudHeight + 20);
            BackColor = Color.FromArgb(58, 62, 70);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            float s = DeviceDpi / 96f;
            var size = new Size((int)Math.Round(HudOverlay.LogicalHudWidth * s), (int)Math.Round(HudOverlay.LogicalHudHeight * s));
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var state = g.Save();
            g.TranslateTransform((Width - size.Width) / 2f, (Height - size.Height) / 2f);
            HudOverlay.DrawBalance(g, s, size, Balance, GameColor, ChatColor, Theme);
            g.Restore(state);
        }
    }
}
