using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TouchThatDial;

/// <summary>Draws the tray icon: a little knob whose pointer follows the balance.</summary>
internal static class TrayIconRenderer
{
    public static Icon Create(int balance, bool bypassed, bool masterMode)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var knob = new RectangleF(2.5f, 2.5f, 27f, 27f);
            using (var fill = new SolidBrush(Color.FromArgb(255, 30, 30, 36)))
                g.FillEllipse(fill, knob);
            Color ringColor = bypassed ? Color.FromArgb(255, 120, 120, 120)
                : masterMode ? Color.FromArgb(255, 61, 220, 151)
                : Color.FromArgb(255, 235, 235, 240);
            using (var ring = new Pen(ringColor, 2.5f))
                g.DrawEllipse(ring, knob);

            // -100 → pointer at 7:30, 0 → 12:00, +100 → 4:30 (like a real 270° knob).
            double angle = (-90 + ChatMix.Clamp(balance) / 100.0 * 135.0) * Math.PI / 180.0;
            float cx = 16f, cy = 16f, r = 10f;
            Color pointer = bypassed ? Color.FromArgb(255, 120, 120, 120)
                : masterMode ? Color.FromArgb(255, 61, 220, 151)
                : balance < 0 ? HudOverlay.GameAccent
                : balance > 0 ? HudOverlay.ChatAccent
                : Color.White;
            using (var pen = new Pen(pointer, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(pen, cx, cy, cx + (float)(Math.Cos(angle) * r), cy + (float)(Math.Sin(angle) * r));

            if (bypassed)
            {
                // Small red "paused" badge
                using var badge = new SolidBrush(Color.FromArgb(255, 232, 64, 64));
                g.FillEllipse(badge, 19, 19, 12, 12);
                using var bar = new SolidBrush(Color.White);
                g.FillRectangle(bar, 22.5f, 22, 2, 6);
                g.FillRectangle(bar, 25.5f, 22, 2, 6);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone(); // the clone owns its own handle
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }
}
