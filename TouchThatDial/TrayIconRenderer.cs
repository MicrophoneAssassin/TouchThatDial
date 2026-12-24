using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace TouchThatDial;

/// <summary>Draws the tray icon: a little knob whose pointer follows the balance.</summary>
internal static class TrayIconRenderer
{
    public static Icon Create(int balance, bool bypassed, bool masterMode, int micLevel = -1, bool mediaMode = false,
        bool appMode = false, int volumeLevel = -1, bool outputMode = false, bool grooveMode = false,
        bool stripMode = false)
    {
        // Master and App Volume modes: the pointer sweeps with the level, like Mic mode.
        bool levelKnob = (masterMode || appMode) && volumeLevel >= 0;
        if (levelKnob) micLevel = -1;
        const int size = 32;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var theme = HudTheme.Dark; // the tray icon looks the same in every theme
            var knob = new RectangleF(2.5f, 2.5f, 27f, 27f);
            using (var fill = new SolidBrush(theme.IconFill))
                g.FillEllipse(fill, knob);
            bool mic = micLevel >= 0;
            Color ringColor = bypassed ? theme.IconRingBypassed
                : mic ? HudOverlay.TrayChat
                : mediaMode ? HudOverlay.TrayGame
                : appMode || stripMode ? theme.AppAccent
                : grooveMode ? theme.GrooveAccent
                : masterMode ? theme.IconRingMaster
                : theme.IconRing;
            using (var ring = new Pen(ringColor, 2.5f))
                g.DrawEllipse(ring, knob);

            // -100 → pointer at 7:30, 0 → 12:00, +100 → 4:30 (like a real 270° knob).
            double angle = levelKnob ? LevelAngle(volumeLevel)
                : mediaMode || appMode ? -90 * Math.PI / 180.0
                : mic ? LevelAngle(micLevel)
                : (-90 + ChatMix.Clamp(balance) / 100.0 * 135.0) * Math.PI / 180.0;
            float cx = 16f, cy = 16f, r = 10f;
            Color pointer = bypassed ? theme.IconPointerBypassed
                : mic ? HudOverlay.TrayChat
                : mediaMode ? HudOverlay.TrayGame
                : appMode || stripMode ? theme.AppAccent
                : grooveMode ? theme.GrooveAccent
                : masterMode ? theme.IconPointerMaster
                : balance < 0 ? HudOverlay.TrayGame
                : balance > 0 ? HudOverlay.TrayChat
                : theme.IconPointer;
            if (outputMode && !bypassed) pointer = theme.IconPointer;
            // Audio Output mode: two pointers, like a selector switch. There is no level to show.
            double[] angles = outputMode ? new[] { -Math.PI * 3 / 4, -Math.PI / 4 } : new[] { angle };
            using (var pen = new Pen(pointer, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                // GrooveBox mode: a low-pass curve instead of a pointer, flat and then falling away.
                if (grooveMode) g.DrawLines(pen, new[] { new PointF(8.5f, 12.5f), new PointF(16.5f, 12.5f), new PointF(22.5f, 21f) });
                // Statsquatch mode: three bars, like that app's own tray icon.
                else if (stripMode)
                {
                    g.DrawLine(pen, 10f, 21f, 10f, 17f);
                    g.DrawLine(pen, 16f, 21f, 16f, 10f);
                    g.DrawLine(pen, 22f, 21f, 22f, 14f);
                }
                else foreach (double a in angles)
                    g.DrawLine(pen, cx, cy, cx + (float)(Math.Cos(a) * r), cy + (float)(Math.Sin(a) * r));
            }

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

    /// <summary>Pointer angle in radians for a 0–100 level: 0% → 7:30, 100% → 4:30.</summary>
    private static double LevelAngle(int level) =>
        (-225 + Math.Clamp(level, 0, 100) / 100.0 * 270.0) * Math.PI / 180.0;
}
