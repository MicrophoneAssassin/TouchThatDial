using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TouchThatDial;

/// <summary>
/// The fonts built into the exe (Fonts folder, SIL Open Font License), for themes and the HUD font setting.
/// </summary>
internal static class HudFonts
{
    /// <summary>The config value and Settings entry for "don't override the theme's font".</summary>
    public const string ThemeDefault = "Theme";

    /// <summary>A font the HUD can use, with the sizing that makes it sit like the others.</summary>
    public sealed record Choice(string Family, float Scale = 1f, float LabelSize = 10.5f);

    private static readonly PrivateFontCollection Bundled = Load();

    private static readonly Choice[] Known =
    {
        new("Segoe UI"),
        new("Bahnschrift"),
        new("Cascadia Mono", LabelSize: 12.5f),
        new("Atkinson Hyperlegible"),
        new("Poppins", Scale: 0.92f),
        new("Chakra Petch"),
        new("Bebas Neue", Scale: 1.15f, LabelSize: 12f),
        new("Audiowide", Scale: 0.95f),
        new("Righteous", Scale: 1.05f),
        new("Press Start 2P", Scale: 0.64f, LabelSize: 13f),
        new("VT323", Scale: 1.25f, LabelSize: 12.5f),
    };

    /// <summary>The choices this PC can draw: the bundled fonts, and whichever of the rest are installed.</summary>
    public static IReadOnlyList<Choice> All { get; } = Available();

    /// <summary>The choice with this name, or null (= the theme's own) for "Theme" and anything unknown.</summary>
    public static Choice? Find(string? name) =>
        All.FirstOrDefault(c => string.Equals(c.Family, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static Choice[] Available()
    {
        using var installed = new InstalledFontCollection();
        var names = Bundled.Families.Concat(installed.Families).Select(f => f.Name).ToHashSet();
        return Known.Where(c => names.Contains(c.Family)).ToArray();
    }

    /// <summary>A bundled family if there is one by this name, else the installed one. Size is in pixels.</summary>
    public static Font Create(string family, float size, FontStyle style)
    {
        var bundled = Bundled.Families.FirstOrDefault(f => f.Name == family);
        return bundled is null
            ? new Font(family, size, style, GraphicsUnit.Pixel)
            // One file per bundled family, so draw its own weight: asking for another would smear it with a fake bold.
            : new Font(bundled, size, bundled.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel);
    }

    private static PrivateFontCollection Load()
    {
        var fonts = new PrivateFontCollection();
        var assembly = typeof(HudFonts).Assembly;
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".ttf", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            // GDI+ reads from this memory for as long as the fonts are used, so it is never freed.
            IntPtr memory = Marshal.AllocCoTaskMem(bytes.Length);
            Marshal.Copy(bytes, 0, memory, bytes.Length);
            fonts.AddMemoryFont(memory, bytes.Length);
        }
        return fonts;
    }
}
