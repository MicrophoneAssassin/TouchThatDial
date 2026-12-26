using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using static TouchThatDial.NativeMethods;

namespace TouchThatDial;

/// <summary>
/// Per-pixel-alpha, click-through, never-activating HUD pill shown near the bottom-centre of the
/// primary monitor. Rendered off-screen with GDI+ and pushed with UpdateLayeredWindow, so it never
/// takes focus from a borderless/fullscreen-windowed game.
/// </summary>
internal sealed class HudOverlay : Form
{
    /// <summary>Set from config (Theme, GameColor / ChatColor). Only touched on the UI thread.</summary>
    public static HudTheme Theme { get; set; } = HudTheme.Dark;
    public static Color GameAccent { get; set; } = ColorText.Parse(AppConfig.DefaultGameColor, AppConfig.DefaultGameColor);
    public static Color ChatAccent { get; set; } = ColorText.Parse(AppConfig.DefaultChatColor, AppConfig.DefaultChatColor);

    /// <summary>Tray icon accents: the default look in every theme, unless the user picked their own colors.</summary>
    public static Color TrayGame { get; set; } = GameAccent;
    public static Color TrayChat { get; set; } = ChatAccent;

    /// <summary>Size of the ChatMix HUD and the mode / status notifications, so switching modes doesn't change it.</summary>
    public const int LogicalHudWidth = 480;
    public const int LogicalHudHeight = 84;

    /// <summary>How much larger the ChatMix text and track are drawn than their base sizes, to fill the HUD.</summary>
    public const float BalanceZoom = 1.2f;

    private const int ListWidth = 460;
    private const int SidePadding = 30; // panel edge to the label / value block
    private const int TrackGap = 14;    // label / value block to the track
    private const int FadeIntervalMs = 15;

    private readonly System.Windows.Forms.Timer _holdTimer = new();
    private readonly System.Windows.Forms.Timer _fadeTimer = new() { Interval = FadeIntervalMs };
    private IntPtr _hBitmap;
    private Point _position;
    private Size _size;
    private int _alpha;
    private bool _onScreen;

    public HudOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = "Touch That Dial HUD";

        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer.Stop();
            if (FadeMs <= 0) HideNow();
            else _fadeTimer.Start();
        };
        _fadeTimer.Tick += (_, _) => FadeStep();

        CreateHandle(); // we drive visibility ourselves via Win32 and never call Show()
    }

    public int HoldMs { get; set; } = 1500;
    public int FadeMs { get; set; } = 250;
    public int BottomOffset { get; set; } = 140;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_NCHITTEST:
                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            case WM_MOUSEACTIVATE:
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
        }
        base.WndProc(ref m);
    }

    // ---- Public API -----------------------------------------------------------

    /// <summary>The Game / Chat crossfade.</summary>
    public void ShowBalance(int balance) =>
        Render((g, s, size) => DrawBalance(g, s, size, balance, GameAccent, ChatAccent, Theme, BalanceZoom));

    /// <summary>A 0–100 level (mic, app, master volume) as a filled bar, styled like the ChatMix HUD.</summary>
    public void ShowLevel(string label, string? caption, int level, Color accent) =>
        Render((g, s, size) => DrawLevel(g, s, size, label, caption, level, accent, Theme, BalanceZoom));

    /// <summary>A media seek: the jump on the left, the track position (or direction) on the right.</summary>
    public void ShowScrub(ScrubResult scrub, Color accent) =>
        Render((g, s, size) => DrawScrub(g, s, size, scrub, accent, Theme, BalanceZoom));

    /// <summary>A step in one direction with no level to show: what moved on the left, arrows on the right.</summary>
    public void ShowNudge(string label, string value, bool forward, Color accent) =>
        Render((g, s, size) => DrawNudge(g, s, size, label, value, forward, accent, Theme, BalanceZoom));

    /// <summary>Mode / status notification.</summary>
    public void ShowMessage(string title, string detail, Color accent, int? holdMs = null) =>
        Render((g, s, size) => DrawMessage(g, s, size, title, detail, accent, Theme), holdMs);

    /// <summary>Most rows the list HUD shows at once; longer lists scroll to keep the selection visible.</summary>
    public const int PickerVisibleRows = 10;
    private const int ListRowHeight = 32;

    /// <summary>A vertical list with one highlighted row, scrolled so rows [top, top + visible) show.</summary>
    public void ShowList(string title, IReadOnlyList<string> items, int selected, int top, Color accent, int? holdMs = null)
    {
        int rows = Math.Min(items.Count, PickerVisibleRows);
        int logicalHeight = 66 + rows * ListRowHeight;
        Render((g, s, size) => DrawList(g, s, size, title, items, selected, top, rows, accent, Theme),
            holdMs, logicalHeight, ListWidth);
    }

    // ---- Rendering --------------------------------------------------------------

    private void Render(Action<Graphics, float, Size> draw, int? holdMs = null, int logicalHeight = LogicalHudHeight,
        int logicalWidth = LogicalHudWidth)
    {
        var screen = Screen.PrimaryScreen!.Bounds;
        float scale = GetPrimaryScale(screen);
        var size = new Size((int)Math.Round(logicalWidth * scale), (int)Math.Round(logicalHeight * scale));

        using (var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType looks wrong on alpha surfaces
                g.Clear(Color.Transparent);
                draw(g, scale, size);
            }
            ReplaceBitmap(bmp.GetHbitmap(Color.FromArgb(0)));
        }

        _size = size;
        _position = new Point(
            screen.Left + (screen.Width - size.Width) / 2,
            screen.Bottom - size.Height - (int)Math.Round(BottomOffset * scale));

        _fadeTimer.Stop();
        _alpha = 255;
        Present();

        // Re-assert topmost every time (games like to grab the top of the z-order), never activate.
        uint flags = SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_NOMOVE | SWP_NOSIZE | (_onScreen ? 0 : SWP_SHOWWINDOW);
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, flags);
        _onScreen = true;

        _holdTimer.Stop();
        _holdTimer.Interval = Math.Max(100, holdMs ?? HoldMs);
        _holdTimer.Start();
    }

    private void Present()
    {
        if (_hBitmap == IntPtr.Zero) return;
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr old = SelectObject(memDc, _hBitmap);
        try
        {
            var dst = new POINT(_position.X, _position.Y);
            var size = new SIZE(_size.Width, _size.Height);
            var src = new POINT(0, 0);
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Clamp(_alpha, 0, 255),
                AlphaFormat = AC_SRC_ALPHA,
            };
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void FadeStep()
    {
        int step = Math.Max(1, 255 * FadeIntervalMs / Math.Max(1, FadeMs));
        _alpha -= step;
        if (_alpha <= 0) HideNow();
        else Present();
    }

    private void HideNow()
    {
        _fadeTimer.Stop();
        _holdTimer.Stop();
        _alpha = 0;
        ShowWindow(Handle, SW_HIDE);
        _onScreen = false;
    }

    private void ReplaceBitmap(IntPtr hBitmap)
    {
        if (_hBitmap != IntPtr.Zero) DeleteObject(_hBitmap);
        _hBitmap = hBitmap;
    }

    private static float GetPrimaryScale(Rectangle screen)
    {
        try
        {
            IntPtr monitor = MonitorFromPoint(new POINT(screen.Left + 1, screen.Top + 1), MONITOR_DEFAULTTOPRIMARY);
            if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
                return dpiX / 96f;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return 1f;
    }

    // ---- Drawing ----------------------------------------------------------------

    /// <summary>The panel outline for the theme's shape, inset to leave room for its glow or shadow.</summary>
    private static GraphicsPath PanelPath(Size size, float s, HudTheme theme)
    {
        float inset = 1 + theme.Margin * s;
        var r = new RectangleF(inset, inset, size.Width - 2 * inset, size.Height - 2 * inset);
        // A full stadium only makes sense for the normal HUD; tall panels (the list) get rounded corners.
        if (theme.Shape == HudShape.Pill && r.Height > 120 * s) return RoundedRect(r, 22 * s);
        return theme.Shape switch
        {
            HudShape.Rounded => RoundedRect(r, 14 * s),
            HudShape.Square => RoundedRect(r, 4 * s),
            HudShape.Cut => CutRect(r, 12 * s),
            _ => PillRect(r),
        };
    }

    private static void DrawPill(Graphics g, float s, Size size, HudTheme theme)
    {
        using var path = PanelPath(size, s, theme);

        if (theme.Shadow is Color shadow)
        {
            // Soft drop shadow: a few widening, fading outlines below the panel.
            var state = g.Save();
            g.TranslateTransform(0, 2 * s);
            for (int i = 4; i >= 1; i--)
            {
                using var pen = new Pen(Color.FromArgb(shadow.A / (i + 1), shadow), i * 2.5f * s) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
            }
            g.Restore(state);
        }

        var bounds = path.GetBounds();
        using Brush fill = theme.PanelFill2 is Color fill2
            ? new LinearGradientBrush(new RectangleF(bounds.X, bounds.Y - 1, bounds.Width, bounds.Height + 2), theme.PanelFill, fill2,
                theme.GradientAcross ? LinearGradientMode.Horizontal : LinearGradientMode.Vertical)
            : new SolidBrush(theme.PanelFill);
        g.FillPath(fill, path);
        if (theme.WoodTrim is Color wood) DrawWoodTrim(g, s, size, path, wood);

        if (theme.BorderGlow is Color glow)
        {
            foreach (float width in new[] { 7f, 4f })
            {
                using var pen = new Pen(Color.FromArgb(glow.A / 2, glow), width * s) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
            }
        }
        using var border = new Pen(theme.PanelBorder, Math.Max(1f, theme.BorderWidth * s));
        g.DrawPath(border, path);
    }

    /// <summary>A wooden cheek at each end of the panel, grain running top to bottom, with a seam against the faceplate.</summary>
    private static void DrawWoodTrim(Graphics g, float s, Size size, GraphicsPath panel, Color wood)
    {
        var bounds = panel.GetBounds();
        int width = Math.Max(3, (int)Math.Round(16 * s));
        int leftEdge = (int)Math.Round(bounds.Left) + width;
        int rightEdge = (int)Math.Round(bounds.Right) - width;

        // Drawn on its own bitmap and used as a brush: clipping to the panel would leave jagged corners.
        using var cheeks = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var cg = Graphics.FromImage(cheeks))
        {
            cg.SmoothingMode = SmoothingMode.AntiAlias;
            DrawCheek(cg, s, new Rectangle(0, 0, leftEdge, size.Height), seamX: leftEdge, seed: 1, wood);
            DrawCheek(cg, s, new Rectangle(rightEdge, 0, size.Width - rightEdge, size.Height), seamX: rightEdge, seed: 2, wood);
        }
        using var brush = new TextureBrush(cheeks, WrapMode.Clamp);
        g.FillPath(brush, panel);
    }

    private static void DrawCheek(Graphics g, float s, Rectangle area, int seamX, int seed, Color wood)
    {
        g.SetClip(area);
        using (var fill = new LinearGradientBrush(new Rectangle(area.X, area.Y - 1, area.Width, area.Height + 2),
                   Ui.Lighten(wood, 0.10f), Ui.Darken(wood, 0.22f), LinearGradientMode.Vertical))
            g.FillRectangle(fill, area);

        // A fixed seed, so the grain stays put while the HUD redraws on every detent.
        var random = new Random(seed);
        float step = Math.Max(4f, 6 * s);
        var points = new PointF[(int)(area.Height / step) + 3];
        for (float x = area.Left; x < area.Right; x += (1.2f + 1.8f * random.NextSingle()) * s)
        {
            // Neighbouring lines share a slow wave, so they bend together the way real grain does.
            float drift = (0.6f + 0.8f * random.NextSingle()) * s;
            for (int i = 0; i < points.Length; i++)
            {
                float y = i * step / s;
                points[i] = new PointF(x + 1.8f * s * MathF.Sin(y / 27f + seed * 2f) + drift * MathF.Sin(y / 11f + seed), i * step);
            }
            bool dark = random.NextSingle() < 0.7f;
            var color = dark ? Ui.Darken(wood, 0.65f) : Ui.Lighten(wood, 0.35f);
            using var pen = new Pen(Color.FromArgb(dark ? random.Next(70, 170) : random.Next(35, 80), color),
                (0.5f + 0.6f * random.NextSingle()) * s);
            g.DrawCurve(pen, points);
        }

        using var seam = new Pen(Color.FromArgb(200, 0, 0, 0), Math.Max(2f, 2.5f * s));
        g.DrawLine(seam, seamX, area.Top, seamX, area.Bottom);
        g.ResetClip();
    }

    /// <summary>CRT-style lines over everything drawn so far, kept inside the panel.</summary>
    private static void DrawScanlines(Graphics g, float s, Size size, HudTheme theme)
    {
        if (theme.Scanlines is not Color lines) return;
        using var path = PanelPath(size, s, theme);
        var state = g.Save();
        g.SetClip(path);
        using var pen = new Pen(lines, Math.Max(1f, 1f * s));
        float step = Math.Max(2f, 3f * s);
        for (float y = 0; y < size.Height; y += step) g.DrawLine(pen, 0, y, size.Width, y);
        g.Restore(state);
    }

    /// <summary>Text with the theme's offset color "glitch" copies behind it, if it has them.</summary>
    private static void DrawText(Graphics g, string text, Font font, Brush brush, RectangleF rect, StringFormat format,
        float s, HudTheme theme)
    {
        if (theme.GlitchA is Color a && theme.GlitchB is Color b)
        {
            float d = 1.5f * s;
            using var ba = new SolidBrush(a);
            using var bb = new SolidBrush(b);
            g.DrawString(text, font, ba, new RectangleF(rect.X - d, rect.Y, rect.Width, rect.Height), format);
            g.DrawString(text, font, bb, new RectangleF(rect.X + d, rect.Y, rect.Width, rect.Height), format);
        }
        g.DrawString(text, font, brush, rect, format);
    }

    /// <summary>Draws the ChatMix pill. Also used by the Settings window's preview.</summary>
    /// <param name="zoom">Enlarges the text and track, but not the panel's outline.</param>
    internal static void DrawBalance(Graphics g, float s, Size size, int balance, Color gameAccent, Color chatAccent,
        HudTheme theme, float zoom = 1f)
    {
        var (game, chat) = ChatMix.Volumes(balance);
        DrawPill(g, s, size, theme);
        float panelScale = s;
        s *= zoom;

        float w = size.Width, h = size.Height;
        float pad = SidePadding * s;
        float sideWidth = 84 * s;
        DrawSide(g, new RectangleF(pad, 0, sideWidth, h), "GAME", $"{ChatMix.Percent(game)}%", game, gameAccent,
            StringAlignment.Near, s, theme);
        DrawSide(g, new RectangleF(w - pad - sideWidth, 0, sideWidth, h), "CHAT", $"{ChatMix.Percent(chat)}%", chat, chatAccent,
            StringAlignment.Far, s, theme);

        float left = pad + sideWidth + TrackGap * s;
        float right = w - pad - sideWidth - TrackGap * s;
        float cx = (left + right) / 2f;
        float cy = h / 2f;
        float half = (right - left) / 2f;
        float thumbX = cx + balance / 100f * half;
        Color accent = balance < 0 ? gameAccent : balance > 0 ? chatAccent : theme.Neutral;

        if (theme.TrackStyle == HudTrackStyle.Blocks)
        {
            DrawSegments(g, s, left, right, cy, count: 24, accent, theme, mid =>
                balance != 0 && (balance < 0 ? mid >= thumbX && mid <= cx : mid <= thumbX && mid >= cx));
            DrawCenterTick(g, s, cx, cy, 12 * s, theme);
            DrawBlockThumb(g, s, thumbX, cy, theme);
        }
        else
        {
            DrawLine(g, theme.Track, theme.TrackWidth * s, left, right, cy);
            if (balance != 0) DrawLine(g, accent, theme.TrackWidth * s, cx, thumbX, cy);
            DrawCenterTick(g, s, cx, cy, 10 * s, theme);

            // Centered, the thumb is quieter: a fainter glow, and no ring unless the theme outlines it.
            if (balance != 0) DrawThumb(g, s, thumbX, cy, accent, glowAlpha: 70, ring: accent, ringWidth: 2.5f, theme);
            else DrawThumb(g, s, thumbX, cy, accent, glowAlpha: 40, ring: theme.ThumbOutline, ringWidth: 1.5f, theme);
        }

        DrawScanlines(g, panelScale, size, theme);
    }

    /// <summary>A label above a value, at one end of the HUD. The value fades toward grey as <paramref name="emphasis"/> (0–1) drops.</summary>
    private static void DrawSide(Graphics g, RectangleF area, string label, string value, float emphasis, Color accent,
        StringAlignment align, float s, HudTheme theme)
    {
        using var labelFont = theme.TextFont(theme.LabelFontSize * s, FontStyle.Bold);
        using var valueFont = theme.NumberFont(19f * s);
        using var format = OneLine(align);

        float cy = area.Height / 2f;
        var labelRect = new RectangleF(area.X, cy - 21 * s, area.Width, 16 * s);
        var valueRect = new RectangleF(area.X, cy - 6 * s, area.Width, 26 * s);

        int valueAlpha = 110 + (int)(145 * emphasis);
        using var labelBrush = new SolidBrush(accent);
        using var valueBrush = new SolidBrush(Color.FromArgb(valueAlpha * theme.ValueText.A / 255, theme.ValueText));
        g.DrawString(label, labelFont, labelBrush, labelRect, format);
        DrawText(g, value, valueFont, valueBrush, valueRect, format, s, theme);
    }

    /// <summary>Single-line text, vertically centred, cut off with "…" if it doesn't fit.</summary>
    private static StringFormat OneLine(StringAlignment align) => new()
    {
        Alignment = align,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap,
        Trimming = StringTrimming.EllipsisCharacter,
    };

    // ---- Track parts --------------------------------------------------------------

    /// <summary>A horizontal line with round ends: the track, or the filled part of it.</summary>
    private static void DrawLine(Graphics g, Color color, float width, float x1, float x2, float cy)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, x1, cy, x2, cy);
    }

    private static void DrawCenterTick(Graphics g, float s, float cx, float cy, float reach, HudTheme theme)
    {
        using var tick = new Pen(theme.Tick, 2 * s);
        g.DrawLine(tick, cx, cy - reach, cx, cy + reach);
    }

    /// <summary>Round thumb with a soft glow and an optional ring.</summary>
    private static void DrawThumb(Graphics g, float s, float x, float cy, Color accent, int glowAlpha, Color? ring,
        float ringWidth, HudTheme theme)
    {
        float glowR = 13 * s, thumbR = 8 * s;
        using var glow = new SolidBrush(Color.FromArgb(glowAlpha, accent));
        using var thumb = new SolidBrush(theme.Thumb);
        g.FillEllipse(glow, x - glowR, cy - glowR, glowR * 2, glowR * 2);
        g.FillEllipse(thumb, x - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
        if (ring is not Color ringColor) return;
        using var ringPen = new Pen(ringColor, ringWidth * s);
        g.DrawEllipse(ringPen, x - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
    }

    /// <summary>Segmented bar (LCD / terminal look). <paramref name="isLit"/> gets the x of each segment's middle.</summary>
    private static void DrawSegments(Graphics g, float s, float left, float right, float cy, int count, Color accent,
        HudTheme theme, Func<float, bool> isLit)
    {
        float width = (right - left) / count;
        float gap = Math.Max(1f, 2f * s);
        float height = 10 * s;
        using var unlit = new SolidBrush(theme.Track);
        using var lit = new SolidBrush(accent);
        for (int i = 0; i < count; i++)
        {
            float x = left + i * width;
            g.FillRectangle(isLit(x + width / 2) ? lit : unlit, x + gap / 2, cy - height / 2, width - gap, height);
        }
    }

    /// <summary>The segmented bar's thumb: an upright block.</summary>
    private static void DrawBlockThumb(Graphics g, float s, float x, float cy, HudTheme theme)
    {
        using var thumb = new SolidBrush(theme.Thumb);
        g.FillRectangle(thumb, x - 2.5f * s, cy - 12 * s, 5 * s, 24 * s);
    }

    // ---- Level and scrub HUDs ---------------------------------------------------

    /// <summary>Draws the level HUD: label and percent on the left, a bar filled from the left on the right.</summary>
    internal static void DrawLevel(Graphics g, float s, Size size, string label, string? caption, int level, Color accent,
        HudTheme theme, float zoom = 1f)
    {
        DrawPill(g, s, size, theme);
        float panelScale = s;
        s *= zoom;
        float frac = Math.Clamp(level, 0, 100) / 100f;

        var (left, right, cy) = DrawLeftSide(g, s, size, label, $"{level}%", 0.35f + 0.65f * frac, accent, theme);
        cy = DrawCaption(g, s, left, right, cy, caption, theme);
        DrawFillTrack(g, s, left, right, cy, frac, accent, theme);
        DrawScanlines(g, panelScale, size, theme);
    }

    /// <summary>Draws the scrub HUD: the jump on the left, then the track position, or arrows if it isn't known.</summary>
    internal static void DrawScrub(Graphics g, float s, Size size, ScrubResult scrub, Color accent, HudTheme theme,
        float zoom = 1f)
    {
        DrawPill(g, s, size, theme);
        float panelScale = s;
        s *= zoom;

        string label = string.IsNullOrEmpty(scrub.App) ? "SCRUB" : scrub.App.ToUpperInvariant();
        // The pixel font draws the true minus sign down at the baseline, like an underscore.
        string minus = theme.NumberFontFamily == "Press Start 2P" ? "-" : "−";
        string value = scrub.Seconds > 0
            ? $"{(scrub.Forward ? "+" : minus)}{scrub.Seconds}s"
            : scrub.Forward ? "FWD" : "BACK";
        var (left, right, cy) = DrawLeftSide(g, s, size, label, value, 1f, accent, theme);

        if (scrub.Position is TimeSpan pos && scrub.Duration is TimeSpan dur && dur > TimeSpan.Zero)
        {
            float frac = (float)Math.Clamp(pos.TotalSeconds / dur.TotalSeconds, 0, 1);
            cy = DrawCaption(g, s, left, right, cy, $"{FormatTime(pos)}  /  {FormatTime(dur)}", theme);
            DrawFillTrack(g, s, left, right, cy, frac, accent, theme);
        }
        else
        {
            DrawChevrons(g, s, left, right, cy, scrub.Forward, accent, theme);
        }
        DrawScanlines(g, panelScale, size, theme);
    }

    /// <summary>Draws the nudge HUD: label and value on the left, arrows pointing the way it moved.</summary>
    internal static void DrawNudge(Graphics g, float s, Size size, string label, string value, bool forward, Color accent,
        HudTheme theme, float zoom = 1f)
    {
        DrawPill(g, s, size, theme);
        float panelScale = s;
        s *= zoom;
        var (left, right, cy) = DrawLeftSide(g, s, size, label, value, 1f, accent, theme);
        DrawChevrons(g, s, left, right, cy, forward, accent, theme);
        DrawScanlines(g, panelScale, size, theme);
    }

    /// <summary>The left label / value block. Returns the track's horizontal span and the vertical centre.</summary>
    private static (float Left, float Right, float Cy) DrawLeftSide(Graphics g, float s, Size size, string label,
        string value, float emphasis, Color accent, HudTheme theme)
    {
        float w = size.Width, h = size.Height;
        float pad = SidePadding * s;
        float sideWidth = 96 * s;
        DrawSide(g, new RectangleF(pad, 0, sideWidth, h), label, value, emphasis, accent, StringAlignment.Near, s, theme);
        return (pad + sideWidth + TrackGap * s, w - pad - 10 * s, h / 2f);
    }

    /// <summary>Small text centred above the track; returns the track's (lowered) centre line.</summary>
    private static float DrawCaption(Graphics g, float s, float left, float right, float cy, string? caption, HudTheme theme)
    {
        if (string.IsNullOrEmpty(caption)) return cy;
        using var font = theme.TextFont(12.5f * s, FontStyle.Regular);
        using var brush = new SolidBrush(theme.DetailText);
        using var format = OneLine(StringAlignment.Center);
        g.DrawString(caption, font, brush, new RectangleF(left, cy - 24 * s, right - left, 18 * s), format);
        return cy + 8 * s;
    }

    /// <summary>A track filled from the left edge to <paramref name="frac"/>, in the theme's track style.</summary>
    private static void DrawFillTrack(Graphics g, float s, float left, float right, float cy, float frac, Color accent,
        HudTheme theme)
    {
        float x = left + frac * (right - left);

        if (theme.TrackStyle == HudTrackStyle.Blocks)
        {
            DrawSegments(g, s, left, right, cy, count: 20, accent, theme, mid => frac > 0 && mid <= x);
            DrawBlockThumb(g, s, x, cy, theme);
            return;
        }

        DrawLine(g, theme.Track, theme.TrackWidth * s, left, right, cy);
        if (frac > 0) DrawLine(g, accent, theme.TrackWidth * s, left, x, cy);
        DrawThumb(g, s, x, cy, accent, glowAlpha: 70, ring: accent, ringWidth: 2.5f, theme);
    }

    /// <summary>A row of arrows pointing the seek direction, brightest at the leading end.</summary>
    private static void DrawChevrons(Graphics g, float s, float left, float right, float cy, bool forward, Color accent,
        HudTheme theme)
    {
        const int count = 5;
        float size = 11 * s, spacing = 20 * s;
        float total = (count - 1) * spacing;
        float start = (left + right) / 2f - total / 2f;
        for (int i = 0; i < count; i++)
        {
            float x = start + i * spacing;
            int lead = forward ? i : count - 1 - i; // 0 = trailing, count-1 = leading
            int alpha = 50 + lead * 205 / (count - 1);
            using var brush = new SolidBrush(Color.FromArgb(alpha * accent.A / 255, accent));
            float d = forward ? 1 : -1;
            g.FillPolygon(brush, new[]
            {
                new PointF(x + d * size * 0.6f, cy),
                new PointF(x - d * size * 0.4f, cy - size * 0.8f),
                new PointF(x - d * size * 0.4f, cy + size * 0.8f),
            });
        }
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private static void DrawMessage(Graphics g, float s, Size size, string title, string detail, Color accent,
        HudTheme theme)
    {
        DrawPill(g, s, size, theme);
        float h = size.Height, cy = h / 2f;
        using var titleFont = theme.TextFont(15.75f * s, FontStyle.Bold);
        using var detailFont = theme.TextFont(13.5f * s, FontStyle.Regular);
        using var format = OneLine(StringAlignment.Center);
        using var titleBrush = new SolidBrush(accent);
        using var detailBrush = new SolidBrush(theme.DetailText);
        DrawText(g, title, titleFont, titleBrush, new RectangleF(18 * s, cy - 25.5f * s, size.Width - 36 * s, 24 * s), format, s, theme);
        g.DrawString(detail, detailFont, detailBrush, new RectangleF(18 * s, cy + 1.5f * s, size.Width - 36 * s, 22.5f * s), format);
        DrawScanlines(g, s, size, theme);
    }

    private static void DrawList(Graphics g, float s, Size size, string title, IReadOnlyList<string> items, int selected,
        int top, int rows, Color accent, HudTheme theme)
    {
        DrawPill(g, s, size, theme);
        using var titleFont = theme.TextFont(15.25f * s, FontStyle.Bold);
        using var rowFont = theme.TextFont(17.75f * s, FontStyle.Regular);
        using var selFont = theme.TextFont(17.75f * s, FontStyle.Bold);
        using var format = OneLine(StringAlignment.Center);
        using var titleBrush = new SolidBrush(accent);
        using var rowBrush = new SolidBrush(theme.DetailText);

        float x = 40 * s, w = size.Width - 80 * s;
        DrawText(g, title, titleFont, titleBrush, new RectangleF(24 * s, 15.5f * s, size.Width - 48 * s, 24.5f * s), format, s, theme);

        float rowH = ListRowHeight * s;
        float y0 = 50.5f * s;
        for (int i = 0; i < rows; i++)
        {
            int idx = top + i;
            if (idx < 0 || idx >= items.Count) break;
            var rect = new RectangleF(x, y0 + i * rowH, w, rowH);
            if (idx == selected)
            {
                using var hi = new SolidBrush(Color.FromArgb(55, accent));
                using var path = RoundedRect(new RectangleF(rect.X, rect.Y + 1 * s, rect.Width, rect.Height - 2 * s), 8 * s);
                g.FillPath(hi, path);
                g.DrawString(items[idx], selFont, titleBrush, rect, format);
            }
            else
            {
                g.DrawString(items[idx], rowFont, rowBrush, rect, format);
            }
        }

        // Scroll hints when rows are hidden above / below.
        if (top > 0) DrawScrollHint(g, s, size, y0 + rowH / 2, up: true, titleBrush);
        if (top + rows < items.Count) DrawScrollHint(g, s, size, y0 + (rows - 1) * rowH + rowH / 2, up: false, titleBrush);
        DrawScanlines(g, s, size, theme);
    }

    /// <summary>A small triangle at the list's right edge.</summary>
    private static void DrawScrollHint(Graphics g, float s, Size size, float cy, bool up, Brush brush)
    {
        float x = size.Width - 28 * s, r = 6.5f * s;
        float d = up ? -1 : 1;
        g.FillPolygon(brush, new[]
        {
            new PointF(x, cy + d * r),
            new PointF(x - r, cy - d * r / 2),
            new PointF(x + r, cy - d * r / 2),
        });
    }

    // ---- Panel shapes -------------------------------------------------------------

    /// <summary>Stadium: fully round ends (the original HUD shape).</summary>
    private static GraphicsPath PillRect(RectangleF r)
    {
        float d = r.Height;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 90, 180);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, r.Height);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Rectangle with the top-left and bottom-right corners cut off at 45°.</summary>
    private static GraphicsPath CutRect(RectangleF r, float cut)
    {
        var path = new GraphicsPath();
        path.AddPolygon(new[]
        {
            new PointF(r.X + cut, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right, r.Bottom - cut),
            new PointF(r.Right - cut, r.Bottom), new PointF(r.X, r.Bottom), new PointF(r.X, r.Y + cut),
        });
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _holdTimer.Dispose();
            _fadeTimer.Dispose();
        }
        ReplaceBitmap(IntPtr.Zero);
        base.Dispose(disposing);
    }
}
