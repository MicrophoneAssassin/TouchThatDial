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
    /// <summary>Set from config (GameColor / ChatColor). Only touched on the UI thread.</summary>
    public static Color GameAccent { get; set; } = ColorText.Parse(AppConfig.DefaultGameColor, AppConfig.DefaultGameColor);
    public static Color ChatAccent { get; set; } = ColorText.Parse(AppConfig.DefaultChatColor, AppConfig.DefaultChatColor);

    public const int LogicalHudWidth = LogicalWidth;
    public const int LogicalHudHeight = LogicalHeight;

    private const int LogicalWidth = 460;
    private const int LogicalHeight = 64;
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

    public void ShowBalance(int balance)
    {
        Render((g, s, size) => DrawBalance(g, s, size, balance, GameAccent, ChatAccent));
    }

    public void ShowMessage(string title, string detail, Color accent, int? holdMs = null) =>
        Render((g, s, size) => DrawMessage(g, s, size, title, detail, accent), holdMs);

    // ---- Rendering --------------------------------------------------------------

    private void Render(Action<Graphics, float, Size> draw, int? holdMs = null)
    {
        var screen = Screen.PrimaryScreen!.Bounds;
        float scale = GetPrimaryScale(screen);
        var size = new Size((int)Math.Round(LogicalWidth * scale), (int)Math.Round(LogicalHeight * scale));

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

    private static void DrawPill(Graphics g, float s, Size size)
    {
        var rect = new RectangleF(1, 1, size.Width - 2, size.Height - 2);
        using var path = RoundedRect(rect, rect.Height / 2f);
        using var fill = new SolidBrush(Color.FromArgb(222, 16, 16, 20));
        using var border = new Pen(Color.FromArgb(46, 255, 255, 255), Math.Max(1f, 1f * s));
        g.FillPath(fill, path);
        g.DrawPath(border, path);
    }

    /// <summary>Draws the ChatMix pill. Also used by the Settings window's preview.</summary>
    internal static void DrawBalance(Graphics g, float s, Size size, int balance, Color gameAccent, Color chatAccent)
    {
        var (game, chat) = ChatMix.Volumes(balance);
        DrawPill(g, s, size);

        float w = size.Width, h = size.Height;
        float pad = 30 * s;
        float sideWidth = 84 * s;

        using var labelFont = new Font("Segoe UI", 10.5f * s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var valueFont = new Font("Segoe UI", 19f * s, FontStyle.Bold, GraphicsUnit.Pixel);

        DrawSide(g, new RectangleF(pad, 0, sideWidth, h), "GAME", game, gameAccent, StringAlignment.Near, labelFont, valueFont, s);
        DrawSide(g, new RectangleF(w - pad - sideWidth, 0, sideWidth, h), "CHAT", chat, chatAccent, StringAlignment.Far, labelFont, valueFont, s);

        // Track
        float left = pad + sideWidth + 14 * s;
        float right = w - pad - sideWidth - 14 * s;
        float cx = (left + right) / 2f;
        float cy = h / 2f;
        float half = (right - left) / 2f;
        float thumbX = cx + balance / 100f * half;

        using (var track = new Pen(Color.FromArgb(60, 255, 255, 255), 6 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(track, left, cy, right, cy);

        Color accent = balance < 0 ? gameAccent : balance > 0 ? chatAccent : Color.White;
        if (balance != 0)
        {
            using var fillPen = new Pen(accent, 6 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(fillPen, cx, cy, thumbX, cy);
        }

        // Centre detent tick
        using (var tick = new Pen(Color.FromArgb(150, 255, 255, 255), 2 * s))
            g.DrawLine(tick, cx, cy - 10 * s, cx, cy + 10 * s);

        // Thumb with soft glow
        float glowR = 13 * s, thumbR = 8 * s;
        using (var glow = new SolidBrush(Color.FromArgb(balance == 0 ? 40 : 70, accent)))
            g.FillEllipse(glow, thumbX - glowR, cy - glowR, glowR * 2, glowR * 2);
        using (var thumb = new SolidBrush(Color.White))
            g.FillEllipse(thumb, thumbX - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
        if (balance != 0)
        {
            using var ring = new Pen(accent, 2.5f * s);
            g.DrawEllipse(ring, thumbX - thumbR, cy - thumbR, thumbR * 2, thumbR * 2);
        }
    }

    private static void DrawSide(Graphics g, RectangleF area, string label, float volume, Color accent,
        StringAlignment align, Font labelFont, Font valueFont, float s)
    {
        using var format = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        float cy = area.Height / 2f;

        var labelRect = new RectangleF(area.X, cy - 21 * s, area.Width, 16 * s);
        var valueRect = new RectangleF(area.X, cy - 6 * s, area.Width, 26 * s);

        // Attenuated side fades toward grey so the dominant side pops.
        int valueAlpha = 110 + (int)(145 * volume);
        using var labelBrush = new SolidBrush(accent);
        using var valueBrush = new SolidBrush(Color.FromArgb(valueAlpha, 255, 255, 255));
        g.DrawString(label, labelFont, labelBrush, labelRect, format);
        g.DrawString($"{ChatMix.Percent(volume)}%", valueFont, valueBrush, valueRect, format);
    }

    private static void DrawMessage(Graphics g, float s, Size size, string title, string detail, Color accent)
    {
        DrawPill(g, s, size);
        float h = size.Height, cy = h / 2f;
        using var titleFont = new Font("Segoe UI", 13f * s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var detailFont = new Font("Segoe UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        using var titleBrush = new SolidBrush(accent);
        using var detailBrush = new SolidBrush(Color.FromArgb(215, 255, 255, 255));
        g.DrawString(title, titleFont, titleBrush, new RectangleF(24 * s, cy - 22 * s, size.Width - 48 * s, 20 * s), format);
        g.DrawString(detail, detailFont, detailBrush, new RectangleF(24 * s, cy, size.Width - 48 * s, 20 * s), format);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 90, 180);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        path.CloseFigure();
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
