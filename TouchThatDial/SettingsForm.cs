using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace TouchThatDial;

/// <summary>The settings chosen in the Settings window.</summary>
internal sealed record SettingsResult(Color GameColor, Color ChatColor, int DetentsToFull);

/// <summary>
/// Settings window: the two ChatMix colors (with a live HUD preview) and how many dial detents it takes
/// to reach 100% Game or 100% Chat, typed in or measured by turning the dial.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly KeyboardHook _hook;
    private readonly Action<SettingsResult> _save;

    private Color _game;
    private Color _chat;

    private readonly Button _gameButton;
    private readonly Button _chatButton;
    private readonly Label _gameHex;
    private readonly Label _chatHex;
    private readonly PreviewPanel _preview;
    private readonly TrackBar _previewBalance;

    private readonly NumericUpDown _detents;
    private readonly Label _perDetent;
    private readonly RadioButton _endToEnd;
    private readonly RadioButton _centerToEnd;
    private readonly Button _measureButton;
    private readonly Button _cancelMeasureButton;
    private readonly Label _measureStatus;

    private bool _measuring;
    private int _position, _min, _max;

    public SettingsForm(AppConfig config, KeyboardHook hook, Action<SettingsResult> save)
    {
        _hook = hook;
        _save = save;
        _game = ColorText.Parse(config.GameColor, AppConfig.DefaultGameColor);
        _chat = ColorText.Parse(config.ChatColor, AppConfig.DefaultChatColor);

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
        swap.Click += (_, _) => { (_game, _chat) = (_chat, _game); RefreshColors(); };
        var defaults = new Button { Text = "Default Colors", AutoSize = true };
        defaults.Click += (_, _) =>
        {
            _game = ColorText.Parse(AppConfig.DefaultGameColor, AppConfig.DefaultGameColor);
            _chat = ColorText.Parse(AppConfig.DefaultChatColor, AppConfig.DefaultChatColor);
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

        root.Controls.Add(colors);
        root.Controls.Add(range);
        root.Controls.Add(buttons);
        Controls.Add(root);

        _hook.MeasureInput += OnMeasureInput;

        RefreshColors();
        RefreshPerDetent();
        RefreshMeasure();
    }

    // ---- Colors --------------------------------------------------------------------------

    private void PickColor(bool isGame)
    {
        using var dialog = new ColorDialog { Color = isGame ? _game : _chat, FullOpen = true, AnyColor = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var picked = Color.FromArgb(255, dialog.Color);
        if (isGame) _game = picked; else _chat = picked;
        RefreshColors();
    }

    private void RefreshColors()
    {
        _gameButton.BackColor = _game;
        _chatButton.BackColor = _chat;
        _gameHex.Text = ColorText.Format(_game);
        _chatHex.Text = ColorText.Format(_chat);
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        _preview.Balance = _previewBalance.Value;
        _preview.GameColor = _game;
        _preview.ChatColor = _chat;
        _preview.Invalidate();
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
        _save(new SettingsResult(_game, _chat, (int)_detents.Value));
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _hook.MeasureInput -= OnMeasureInput;
        _hook.Measuring = false;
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
            HudOverlay.DrawBalance(g, s, size, Balance, GameColor, ChatColor);
            g.Restore(state);
        }
    }
}
