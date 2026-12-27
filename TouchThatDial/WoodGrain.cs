using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TouchThatDial;

/// <summary>
/// Draws a walnut plank, grain running top to bottom: wavering growth rings of uneven width, streaks of darker
/// heartwood, fine fibres and short open pores.
/// </summary>
internal static class WoodGrain
{
    private const int Samples = 3; // per pixel and axis, so fine grain blurs instead of shimmering at small sizes

    /// <summary>Fills <paramref name="area"/> of a 32bpp ARGB bitmap. The same seed always gives the same plank.</summary>
    /// <param name="s">Pixels per logical pixel; the grain scales with it.</param>
    public static void Fill(Bitmap bitmap, Rectangle area, float s, int seed, Color wood)
    {
        var dark = Ui.Darken(wood, 0.72f);
        var light = Ui.Lighten(wood, 0.24f);
        var row = new int[area.Width];
        var data = bitmap.LockBits(area, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int py = 0; py < area.Height; py++)
            {
                for (int px = 0; px < area.Width; px++)
                {
                    float tone = 0;
                    for (int j = 0; j < Samples; j++)
                        for (int i = 0; i < Samples; i++)
                            tone += Tone((px + (i + 0.5f) / Samples) / s, (py + (j + 0.5f) / Samples) / s, seed);
                    tone = Math.Clamp(tone / (Samples * Samples), 0f, 1f);
                    row[px] = (tone < 0.5f ? Mix(dark, wood, tone * 2) : Mix(wood, light, tone * 2 - 1)).ToArgb();
                }
                Marshal.Copy(row, 0, data.Scan0 + py * data.Stride, row.Length);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>Brightness at a point in logical pixels: 0 = darkest line, 0.5 = the base color, 1 = lightest.</summary>
    private static float Tone(float x, float y, int seed)
    {
        // The heart of the tree is off to one side of the plank, so the rings pass through as long lines and never
        // close into arches (on a strip this narrow those look like arrows). Slow waves bend neighbours together.
        float across = seed % 2 != 0 ? x : 17f - x;
        float distance = 60f + 0.8f * across
            + 5.5f * (Noise(across / 30f, y / 34f, seed) - 0.5f)
            + 2.2f * (Noise(across / 9f, y / 19f, seed + 10) - 0.5f);

        // Uneven ring widths. Each ring darkens slowly, then ends in a thin dark line.
        float rings = distance / 2.3f + 0.9f * Noise(distance / 4f, 0.5f, seed + 20);
        float ring = rings - MathF.Floor(rings);
        float line = Smooth(0.45f, 0.88f, ring) * (1 - Smooth(0.92f, 1f, ring));
        float strength = 0.26f + 0.28f * Noise(MathF.Floor(rings) * 1.7f, y / 45f, seed + 30);

        float streak = Noise(distance / 3.5f, y / 70f, seed + 40) - 0.5f;
        float fibre = Noise(x / 0.55f, y / 16f, seed + 50) - 0.5f;
        float pore = Smooth(0.74f, 0.9f, Noise(x / 0.6f, y / 3.2f, seed + 60));

        return 0.60f - strength * line + 0.50f * streak + 0.20f * fibre - 0.20f * pore;
    }

    private static Color Mix(Color a, Color b, float t) => Color.FromArgb(255,
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Smooth value noise, 0 to 1.</summary>
    private static float Noise(float x, float y, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float tx = Smooth(0, 1, x - ix), ty = Smooth(0, 1, y - iy);
        float top = Hash(ix, iy, seed) + (Hash(ix + 1, iy, seed) - Hash(ix, iy, seed)) * tx;
        float bottom = Hash(ix, iy + 1, seed) + (Hash(ix + 1, iy + 1, seed) - Hash(ix, iy + 1, seed)) * tx;
        return top + (bottom - top) * ty;
    }

    private static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177;
            h = (h ^ (h >> 16)) * 2246822519;
            return (h ^ (h >> 13)) / (float)uint.MaxValue;
        }
    }
}
