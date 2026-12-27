using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace TouchThatDial;

/// <summary>Which look the app's own windows and menus use. Doesn't affect the HUD (that's the HUD theme).</summary>
internal enum AppThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>Colors for the Settings window and tray menu.</summary>
internal sealed record UiPalette
{
    public required bool IsDark { get; init; }
    /// <summary>Window and page background.</summary>
    public required Color Back { get; init; }
    /// <summary>Sidebar and button bar.</summary>
    public required Color Surface { get; init; }
    /// <summary>Raised things: buttons, inputs, tiles, the selected sidebar entry.</summary>
    public required Color Control { get; init; }
    public required Color ControlHover { get; init; }
    public required Color ControlPressed { get; init; }
    public required Color Border { get; init; }
    public required Color Text { get; init; }
    public required Color Subtext { get; init; }
    public required Color Disabled { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentText { get; init; }

    public static UiPalette Light(Color accent) => new()
    {
        IsDark = false,
        Back = Color.FromArgb(249, 249, 249),
        Surface = Color.FromArgb(240, 240, 240),
        Control = Color.FromArgb(255, 255, 255),
        ControlHover = Color.FromArgb(246, 246, 246),
        ControlPressed = Color.FromArgb(235, 235, 235),
        Border = Color.FromArgb(214, 214, 214),
        Text = Color.FromArgb(26, 26, 26),
        Subtext = Color.FromArgb(96, 96, 96),
        Disabled = Color.FromArgb(160, 160, 160),
        Accent = Ui.Darken(accent, 0.12f),
        AccentHover = Ui.Darken(accent, 0.22f),
        AccentText = Color.White,
    };

    public static UiPalette Dark(Color accent) => new()
    {
        IsDark = true,
        Back = Color.FromArgb(32, 32, 32),
        Surface = Color.FromArgb(26, 26, 26),
        Control = Color.FromArgb(45, 45, 45),
        ControlHover = Color.FromArgb(55, 55, 55),
        ControlPressed = Color.FromArgb(40, 40, 40),
        Border = Color.FromArgb(70, 70, 70),
        Text = Color.FromArgb(255, 255, 255),
        Subtext = Color.FromArgb(172, 172, 172),
        Disabled = Color.FromArgb(110, 110, 110),
        Accent = Ui.Lighten(accent, 0.25f),
        AccentHover = Ui.Lighten(accent, 0.38f),
        AccentText = Color.FromArgb(20, 20, 20),
    };
}

/// <summary>Theme state and helpers for the app's own windows: light/dark palette, native dark hints, drawing.</summary>
internal static class Ui
{
    public static UiPalette P { get; private set; } = UiPalette.Light(Color.FromArgb(0, 120, 212));
    public static AppThemeMode Mode { get; private set; } = AppThemeMode.System;
    /// <summary>Raised on the UI thread when the palette changed (mode changed, or Windows' theme or accent did).</summary>
    public static event Action? Changed;

    private static SynchronizationContext? _sync;
    private static bool _started;

    public static AppThemeMode ParseMode(string? text) =>
        Enum.TryParse(text?.Trim(), ignoreCase: true, out AppThemeMode mode) && Enum.IsDefined(mode) ? mode : AppThemeMode.System;

    public static string ModeName(AppThemeMode mode) => mode switch
    {
        AppThemeMode.System => "Use system setting",
        AppThemeMode.Light => "Light",
        AppThemeMode.Dark => "Dark",
        _ => mode.ToString(),
    };

    /// <summary>Call once on the UI thread, before any window or menu is created.</summary>
    public static void Start(AppThemeMode mode)
    {
        _sync = SynchronizationContext.Current;
        Mode = mode;
        Rebuild(raise: false);
        if (_started) return;
        _started = true;
        ToolStripManager.Renderer = new ModernMenuRenderer();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                (_sync ?? new SynchronizationContext()).Post(_ => Rebuild(raise: true), null);
        };
    }

    public static void SetMode(AppThemeMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        Rebuild(raise: true);
    }

    private static void Rebuild(bool raise)
    {
        bool dark = Mode == AppThemeMode.Dark || (Mode == AppThemeMode.System && SystemUsesDark());
        var accent = SystemAccent();
        var next = dark ? UiPalette.Dark(accent) : UiPalette.Light(accent);
        if (next == P) return;
        P = next;
        if (raise) Changed?.Invoke();
    }

    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch { return false; }
    }

    private static Color SystemAccent()
    {
        try
        {
            var c = new UISettings().GetColorValue(UIColorType.Accent);
            return Color.FromArgb(c.R, c.G, c.B);
        }
        catch { return Color.FromArgb(0, 120, 212); }
    }

    public static Color Lighten(Color c, float amount) => Mix(c, Color.White, amount);
    public static Color Darken(Color c, float amount) => Mix(c, Color.Black, amount);

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        a.A, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static Color WithAlpha(Color c, int alpha) => Color.FromArgb(alpha, c);

    // ---- Fonts -----------------------------------------------------------------------------

    private static readonly Lazy<string> TextFamily = new(() =>
    {
        using var fonts = new InstalledFontCollection();
        return fonts.Families.Any(f => f.Name == "Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    });

    private static readonly Lazy<string> DisplayFamily = new(() =>
    {
        using var fonts = new InstalledFontCollection();
        return fonts.Families.Any(f => f.Name == "Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI Semibold";
    });

    public static Font Body(float size = 9f) => new(TextFamily.Value, size);
    public static Font Strong(float size = 9f) => new(TextFamily.Value, size, FontStyle.Bold);
    public static Font Title(float size = 20f) => new(DisplayFamily.Value, size, DisplayFamily.Value.EndsWith("Display") ? FontStyle.Bold : FontStyle.Regular);

    // ---- Drawing ---------------------------------------------------------------------------

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    // ---- Applying the palette to controls --------------------------------------------------

    /// <summary>Marks a label as secondary text.</summary>
    public const string HintTag = "hint";
    /// <summary>Marks a panel as drawn on the sidebar color.</summary>
    public const string SurfaceTag = "surface";

    /// <summary>Colors a control and everything inside it. Cheap enough to repeat on a theme change.</summary>
    public static void Apply(Control control)
    {
        switch (control)
        {
            case Form form:
                form.BackColor = P.Back;
                form.ForeColor = P.Text;
                StyleWindow(form);
                break;
            case Label label:
                label.ForeColor = Equals(label.Tag, HintTag) ? P.Subtext : P.Text;
                break;
            case ComboBox combo:
                combo.BackColor = P.Control;
                combo.ForeColor = P.Text;
                combo.FlatStyle = FlatStyle.Standard;
                Native(combo, "CFD");
                break;
            case NumericUpDown spin:
                spin.BackColor = P.Control;
                spin.ForeColor = P.Text;
                spin.BorderStyle = BorderStyle.FixedSingle;
                Native(spin, "Explorer");
                foreach (Control inner in spin.Controls) Native(inner, "Explorer");
                break;
            case ModernButton or ModernCheckBox or ModernRadioButton or ModernSlider or ModernNavButton:
                control.Invalidate();
                break;
            case ScrollableControl scroll when scroll.AutoScroll:
                scroll.BackColor = P.Back;
                scroll.ForeColor = P.Text;
                Native(scroll, "Explorer");
                break;
            case Panel or TableLayoutPanel or FlowLayoutPanel:
                control.BackColor = Equals(control.Tag, SurfaceTag) ? P.Surface : P.Back;
                control.ForeColor = P.Text;
                break;
        }
        foreach (Control child in control.Controls) Apply(child);
        control.Invalidate();
    }

    /// <summary>Dark title bar and caption that match the window (Windows 11; harmless elsewhere).</summary>
    public static void StyleWindow(Form form)
    {
        if (!form.IsHandleCreated) return;
        try
        {
            int dark = P.IsDark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            int caption = ToColorRef(P.Back);
            DwmSetWindowAttribute(form.Handle, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR
            int text = ToColorRef(P.Text);
            DwmSetWindowAttribute(form.Handle, 36, ref text, sizeof(int)); // DWMWA_TEXT_COLOR
            int border = ToColorRef(P.Border);
            DwmSetWindowAttribute(form.Handle, 34, ref border, sizeof(int)); // DWMWA_BORDER_COLOR
        }
        catch { /* cosmetic */ }
    }

    /// <summary>Rounded corners on a pop-up window (menus), where Windows 11 allows it.</summary>
    public static void RoundCorners(IntPtr handle)
    {
        try
        {
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
        }
        catch { /* cosmetic */ }
    }

    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static void Native(Control control, string cls)
    {
        if (!control.IsHandleCreated) control.HandleCreated += (_, _) => Native(control, cls);
        else
        {
            try { SetWindowTheme(control.Handle, P.IsDark ? $"DarkMode_{cls}" : "Explorer", null); }
            catch { /* cosmetic */ }
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? subAppName, string? subIdList);
}

// ==== Controls ====================================================================================

/// <summary>Flat button with rounded corners. Primary = filled with the accent color. Swatch = shows a picked color.</summary>
internal sealed class ModernButton : Button
{
    private bool _hover, _down;

    public bool Primary { get; set; }
    public Color? Swatch { get; set; }

    public ModernButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Padding = new Padding(14, 5, 14, 5);
        Margin = new Padding(3, 3, 6, 3);
        Cursor = Cursors.Hand;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(text.Width + Padding.Horizontal + 4, text.Height + Padding.Vertical + 4);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Ui.P;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Back);
        Ui.Smooth(g);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill, border, text;
        if (Swatch is Color swatch)
        {
            fill = swatch;
            border = _hover ? p.Text : p.Border;
            text = p.Text;
        }
        else if (Primary)
        {
            fill = !Enabled ? p.Disabled : _down ? Ui.Darken(p.Accent, 0.1f) : _hover ? p.AccentHover : p.Accent;
            border = fill;
            text = p.AccentText;
        }
        else
        {
            fill = _down ? p.ControlPressed : _hover ? p.ControlHover : p.Control;
            border = p.Border;
            text = Enabled ? p.Text : p.Disabled;
        }

        using (var path = Ui.RoundRect(rect, 5))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        if (Focused && ShowFocusCues)
        {
            using var path = Ui.RoundRect(RectangleF.Inflate(rect, -2.5f, -2.5f), 3);
            using var pen = new Pen(Primary ? p.AccentText : p.Accent, 1.5f);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
}

/// <summary>Shared drawing for the check box and radio button: a glyph, a gap, then the label.</summary>
internal static class ToggleGlyph
{
    public const int Glyph = 18;
    public const int Gap = 8;

    public static Size Measure(Control c, Size proposed) =>
        new(Glyph + Gap + TextRenderer.MeasureText(c.Text, c.Font).Width + 4, Math.Max(Glyph, TextRenderer.MeasureText("A", c.Font).Height) + 6);

    public static void Paint(Control c, Graphics g, bool isChecked, bool hover, bool radio, bool focusCues)
    {
        var p = Ui.P;
        g.Clear(c.Parent?.BackColor ?? p.Back);
        Ui.Smooth(g);
        bool on = c.Enabled;
        var box = new RectangleF(1, (c.Height - Glyph) / 2f, Glyph - 1.5f, Glyph - 1.5f);

        Color fill = isChecked ? (on ? p.Accent : p.Disabled) : hover && on ? p.ControlHover : p.Control;
        Color border = isChecked ? fill : on ? (hover ? p.Subtext : p.Border) : p.Disabled;
        using (var path = radio ? EllipsePath(box) : Ui.RoundRect(box, 4))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border, 1.2f))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        if (isChecked)
        {
            using var mark = new Pen(p.AccentText, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var inner = new SolidBrush(p.AccentText);
            if (radio) g.FillEllipse(inner, RectangleF.Inflate(box, -5f, -5f));
            else g.DrawLines(mark, new[]
            {
                new PointF(box.X + box.Width * 0.26f, box.Y + box.Height * 0.54f),
                new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.72f),
                new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.30f),
            });
        }
        if (c.Focused && focusCues)
        {
            using var ring = new Pen(p.Accent, 1.5f);
            using var path = radio ? EllipsePath(RectangleF.Inflate(box, 2.5f, 2.5f)) : Ui.RoundRect(RectangleF.Inflate(box, 2.5f, 2.5f), 6);
            g.DrawPath(ring, path);
        }
        var textRect = new Rectangle(Glyph + Gap, 0, c.Width - Glyph - Gap, c.Height);
        TextRenderer.DrawText(g, c.Text, c.Font, textRect, on ? p.Text : p.Disabled,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private static GraphicsPath EllipsePath(RectangleF r)
    {
        var path = new GraphicsPath();
        path.AddEllipse(r);
        return path;
    }
}

internal sealed class ModernCheckBox : CheckBox
{
    private bool _hover;

    public ModernCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    public override Size GetPreferredSize(Size proposedSize) => ToggleGlyph.Measure(this, proposedSize);
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e) => ToggleGlyph.Paint(this, e.Graphics, Checked, _hover, radio: false, ShowFocusCues);
}

internal sealed class ModernRadioButton : RadioButton
{
    private bool _hover;

    public ModernRadioButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand;
    }

    public override Size GetPreferredSize(Size proposedSize) => ToggleGlyph.Measure(this, proposedSize);
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e) => ToggleGlyph.Paint(this, e.Graphics, Checked, _hover, radio: true, ShowFocusCues);
}

/// <summary>Slider with a filled accent track and a round thumb. Same members as TrackBar that the Settings window uses.</summary>
internal sealed class ModernSlider : Control
{
    private int _min, _max = 100, _value;
    private bool _drag, _hover;

    public event EventHandler? ValueChanged;

    public int Minimum { get => _min; set { _min = value; _value = Math.Clamp(_value, _min, Math.Max(_min, _max)); Invalidate(); } }
    public int Maximum { get => _max; set { _max = value; _value = Math.Clamp(_value, _min, Math.Max(_min, _max)); Invalidate(); } }
    public int SmallChange { get; set; } = 1;
    public int LargeChange { get; set; } = 10;

    public int Value
    {
        get => _value;
        set
        {
            int next = Math.Clamp(value, _min, Math.Max(_min, _max));
            if (next == _value) return;
            _value = next;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ModernSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(200, 28);
    }

    private float ThumbRadius => Height * 0.3f;
    private float TrackLeft => ThumbRadius + 1;
    private float TrackRight => Width - ThumbRadius - 1;

    private float ThumbX => _max == _min ? TrackLeft : TrackLeft + (TrackRight - TrackLeft) * (_value - _min) / (_max - _min);

    private void SetFromMouse(int x)
    {
        float t = (x - TrackLeft) / Math.Max(1, TrackRight - TrackLeft);
        Value = _min + (int)Math.Round(Math.Clamp(t, 0, 1) * (_max - _min));
    }

    protected override void OnMouseDown(MouseEventArgs e) { Focus(); _drag = true; SetFromMouse(e.X); base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (_drag) SetFromMouse(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _drag = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { Value += Math.Sign(e.Delta) * SmallChange; base.OnMouseWheel(e); }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown
        || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down: Value -= SmallChange; break;
            case Keys.Right or Keys.Up: Value += SmallChange; break;
            case Keys.PageDown: Value -= LargeChange; break;
            case Keys.PageUp: Value += LargeChange; break;
            case Keys.Home: Value = _min; break;
            case Keys.End: Value = _max; break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Ui.P;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Back);
        Ui.Smooth(g);

        float cy = Height / 2f, thick = Math.Max(4f, Height / 7f), x = ThumbX;
        using (var track = new SolidBrush(p.Border))
        using (var path = Ui.RoundRect(new RectangleF(TrackLeft, cy - thick / 2, TrackRight - TrackLeft, thick), thick / 2))
            g.FillPath(track, path);
        using (var filled = new SolidBrush(Enabled ? p.Accent : p.Disabled))
        using (var path = Ui.RoundRect(new RectangleF(TrackLeft, cy - thick / 2, Math.Max(thick, x - TrackLeft), thick), thick / 2))
            g.FillPath(filled, path);

        float r = ThumbRadius * (_drag ? 0.8f : _hover ? 1.05f : 1f);
        using (var ring = new SolidBrush(p.Control))
        using (var edge = new Pen(p.Border))
        {
            g.FillEllipse(ring, x - r, cy - r, r * 2, r * 2);
            g.DrawEllipse(edge, x - r, cy - r, r * 2, r * 2);
        }
        float dot = r * 0.5f * (_drag ? 0.8f : 1f);
        using (var core = new SolidBrush(Enabled ? p.Accent : p.Disabled))
            g.FillEllipse(core, x - dot, cy - dot, dot * 2, dot * 2);
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(p.Accent, 1.5f);
            g.DrawEllipse(focus, x - r - 2.5f, cy - r - 2.5f, (r + 2.5f) * 2, (r + 2.5f) * 2);
        }
    }
}

/// <summary>Sidebar entry: a radio button underneath (arrow keys and screen readers work), drawn as a rounded item.</summary>
internal sealed class ModernNavButton : RadioButton
{
    private bool _hover;

    public ModernNavButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AutoSize = false;
        Size = new Size(144, 36);
        Margin = new Padding(0, 0, 0, 3);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Ui.P;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Surface);
        Ui.Smooth(g);
        var item = new RectangleF(0, 0, Width - 1, Height - 1);
        if (Checked || _hover)
        {
            using var path = Ui.RoundRect(item, 6);
            using var fill = new SolidBrush(Checked ? p.Control : p.ControlHover);
            g.FillPath(fill, path);
        }
        if (Checked)
        {
            float bar = Math.Max(3f, Height / 12f);
            using var path = Ui.RoundRect(new RectangleF(1, Height * 0.26f, bar, Height * 0.48f), bar / 2);
            using var accent = new SolidBrush(p.Accent);
            g.FillPath(accent, path);
        }
        int pad = (int)(Math.Max(3f, Height / 12f) * 4);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(pad, 0, Width - pad, Height), p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (Focused && ShowFocusCues)
        {
            using var path = Ui.RoundRect(RectangleF.Inflate(item, -1.5f, -1.5f), 5);
            using var pen = new Pen(p.Accent, 1.5f);
            g.DrawPath(pen, path);
        }
    }
}

// ==== Menus =======================================================================================

/// <summary>Windows 11 look for the tray menu, in either palette: flat, rounded hover pill, thin separators.</summary>
internal sealed class ModernMenuRenderer : ToolStripProfessionalRenderer
{
    public ModernMenuRenderer() : base(new MenuColors()) => RoundedEdges = false;

    private sealed class MenuColors : ProfessionalColorTable
    {
        public MenuColors() => UseSystemColors = false;
        public override Color ToolStripDropDownBackground => Ui.P.Control;
        public override Color ImageMarginGradientBegin => Ui.P.Control;
        public override Color ImageMarginGradientMiddle => Ui.P.Control;
        public override Color ImageMarginGradientEnd => Ui.P.Control;
        public override Color MenuBorder => Ui.P.Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Ui.P.ControlHover;
        public override Color SeparatorDark => Ui.P.Border;
        public override Color SeparatorLight => Ui.P.Border;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Ui.P.Control);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is not ToolStripDropDown) return;
        using var pen = new Pen(Ui.P.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        if (!item.Selected && !(item is ToolStripMenuItem { DropDown: { Visible: true } })) return;
        if (!item.Enabled) return;
        var g = e.Graphics;
        Ui.Smooth(g);
        var rect = new RectangleF(4, 1, item.Width - 8, item.Height - 2);
        using var path = Ui.RoundRect(rect, 4);
        using var brush = new SolidBrush(Ui.P.IsDark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(235, 235, 235));
        g.FillPath(brush, path);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(Ui.P.Border);
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Ui.P.Text : Ui.P.Disabled;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Enabled == false ? Ui.P.Disabled : Ui.P.Subtext;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        Ui.Smooth(g);
        var r = e.ImageRectangle;
        using var pen = new Pen(Ui.P.Accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.54f),
            new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.74f),
            new PointF(r.X + r.Width * 0.78f, r.Y + r.Height * 0.28f),
        });
    }
}
