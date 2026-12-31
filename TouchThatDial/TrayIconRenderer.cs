using System.Drawing.Imaging;

namespace TouchThatDial;

/// <summary>
/// Draws the tray icon: a little pixel-art knob whose pointer follows the balance. Every pixel is placed on the
/// taskbar's own grid with hard edges, so Windows has nothing to scale or blur.
/// </summary>
internal static class TrayIconRenderer
{
    /// <param name="size">Icon size in pixels; 0 = the size the taskbar shows.</param>
    public static Icon Create(int balance, bool bypassed, bool masterMode, int micLevel = -1, bool mediaMode = false,
        bool appMode = false, int volumeLevel = -1, bool outputMode = false, bool grooveMode = false,
        bool stripMode = false, int size = 0)
    {
        if (size <= 0) size = SystemInformation.SmallIconSize.Width;

        // Master and App Volume modes: the pointer sweeps with the level, like Mic mode.
        bool levelKnob = (masterMode || appMode) && volumeLevel >= 0;
        if (levelKnob) micLevel = -1;
        bool mic = micLevel >= 0;

        var theme = HudTheme.Dark; // the tray icon looks the same in every theme
        Color ring = bypassed ? theme.IconRingBypassed
            : mic ? HudOverlay.TrayChat
            : mediaMode ? HudOverlay.TrayGame
            : appMode || stripMode ? theme.AppAccent
            : grooveMode ? theme.GrooveAccent
            : masterMode ? theme.IconRingMaster
            : theme.IconRing;
        Color pointer = bypassed ? theme.IconPointerBypassed
            : outputMode ? theme.IconPointer
            : mic ? HudOverlay.TrayChat
            : mediaMode ? HudOverlay.TrayGame
            : appMode || stripMode ? theme.AppAccent
            : grooveMode ? theme.GrooveAccent
            : masterMode ? theme.IconPointerMaster
            : balance < 0 ? HudOverlay.TrayGame
            : balance > 0 ? HudOverlay.TrayChat
            : theme.IconPointer;

        // Dark colors, like the default Chat purple, get lost on the dark knob.
        if (!bypassed && pointer.GetBrightness() < 0.5f) pointer = Mix(pointer, Color.White, 0.25);

        // -100 → pointer at 7:30, 0 → 12:00, +100 → 4:30 (like a real 270° knob).
        double angle = levelKnob ? LevelAngle(volumeLevel)
            : mediaMode || appMode ? -Math.PI / 2
            : mic ? LevelAngle(micLevel)
            : (-90 + ChatMix.Clamp(balance) / 100.0 * 135.0) * Math.PI / 180.0;

        // The mark on the knob, as lines from the center, measured in sixteenths of the icon.
        (double X1, double Y1, double X2, double Y2)[] mark =
            // GrooveBox mode: a low-pass curve instead of a pointer, flat and then falling away.
            grooveMode ? [(-4, -2, 0, -2), (0, -2, 3, 3)]
            // Statsquatch mode: three bars, like that app's own tray icon.
            : stripMode ? [(-3, 1.5, -3, 2.5), (0, -3, 0, 2.5), (3, -0.5, 3, 2.5)]
            // Audio Output mode: two pointers, like a selector switch. There is no level to show.
            : outputMode ? [Pointer(-Math.PI * 3 / 4), Pointer(-Math.PI / 4)]
            : [Pointer(angle)];

        using var bmp = Draw(size, theme.IconFill, ring, pointer, mark, bypassed);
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

    private static Bitmap Draw(int size, Color body, Color ring, Color pointer,
        (double X1, double Y1, double X2, double Y2)[] mark, bool paused)
    {
        int block = Math.Max(1, size / 16); // big icons get bigger pixels rather than more of them
        int grid = size / block;
        double unit = 16.0 / grid;

        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        for (int row = 0; row < grid; row++)
        for (int col = 0; col < grid; col++)
        {
            // Center of this pixel, in sixteenths of the icon from the middle.
            double x = (col + 0.5) * unit - 8, y = (row + 0.5) * unit - 8;
            if (Pixel(x, y, body, ring, pointer, mark, paused) is not Color color) continue;
            for (int dy = 0; dy < block; dy++)
            for (int dx = 0; dx < block; dx++)
                bmp.SetPixel(col * block + dx, row * block + dy, color);
        }
        return bmp;
    }

    /// <summary>The color at a point, or null outside the knob. Light comes from the top left.</summary>
    private static Color? Pixel(double x, double y, Color body, Color ring, Color pointer,
        (double X1, double Y1, double X2, double Y2)[] mark, bool paused)
    {
        if (paused)
        {
            // Small red "paused" badge, with a gap around it so it stands clear of the knob.
            double bx = x - 4, by = y - 4, badge = Math.Sqrt(bx * bx + by * by);
            if (badge < 4.1)
                return Math.Abs(by) < 2 && Math.Abs(bx) is > 0.9 and < 2 ? Color.White : Color.FromArgb(232, 64, 64);
            if (badge < 5.1) return null;
        }

        double r = Math.Sqrt(x * x + y * y);
        if (r > 8) return null;
        double light = -(x + y) / (r * Math.Sqrt(2)); // 1 facing the light, -1 facing away
        if (r > 6.4) return light > 0.82 ? Mix(ring, Color.White, 0.45) : light < -0.45 ? Mix(ring, Color.Black, 0.3) : ring;

        if (OnMark(x, y, mark)) return pointer;
        if (OnMark(x - 1, y - 1, mark)) return Mix(body, Color.Black, 0.6); // the mark's shadow
        if (r > 5.2) return light > 0.4 ? Mix(body, Color.White, 0.3) : light < -0.4 ? Mix(body, Color.Black, 0.4) : body;
        return x + y < -3 ? Mix(body, Color.White, 0.14) : body;
    }

    private static bool OnMark(double x, double y, (double X1, double Y1, double X2, double Y2)[] mark)
    {
        foreach (var (x1, y1, x2, y2) in mark)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double t = Math.Clamp(((x - x1) * dx + (y - y1) * dy) / (dx * dx + dy * dy), 0, 1);
            double ox = x - x1 - t * dx, oy = y - y1 - t * dy;
            if (ox * ox + oy * oy < 0.95 * 0.95) return true;
        }
        return false;
    }

    private static (double, double, double, double) Pointer(double angle) =>
        (0, 0, Math.Cos(angle) * 4.5, Math.Sin(angle) * 4.5);

    private static Color Mix(Color a, Color b, double amount) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * amount), (int)(a.G + (b.G - a.G) * amount), (int)(a.B + (b.B - a.B) * amount));

    /// <summary>Pointer angle in radians for a 0–100 level: 0% → 7:30, 100% → 4:30.</summary>
    private static double LevelAngle(int level) =>
        (-225 + Math.Clamp(level, 0, 100) / 100.0 * 270.0) * Math.PI / 180.0;
}
