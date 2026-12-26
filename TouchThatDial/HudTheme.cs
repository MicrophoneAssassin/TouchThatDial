namespace TouchThatDial;

/// <summary>Outline of the HUD panel. Theme = use the theme's own.</summary>
public enum HudShape
{
    Theme,
    Pill,
    Rounded,
    Square,
    Cut,
}

internal enum HudTrackStyle
{
    /// <summary>Round-capped line with a round thumb.</summary>
    Line,
    /// <summary>Segmented bar with a block thumb (LCD / terminal).</summary>
    Blocks,
}

internal static class HudShapes
{
    public static IReadOnlyList<HudShape> All { get; } = Enum.GetValues<HudShape>();

    public static string Name(HudShape shape) => shape switch
    {
        HudShape.Theme => "Theme's own",
        HudShape.Pill => "Pill",
        HudShape.Rounded => "Rounded square",
        HudShape.Square => "Square",
        HudShape.Cut => "Cut corners",
        _ => shape.ToString(),
    };

    /// <summary>Reads the config value; anything unknown = Theme.</summary>
    public static HudShape Parse(string? text) =>
        Enum.TryParse(text?.Trim(), ignoreCase: true, out HudShape shape) && Enum.IsDefined(shape) ? shape : HudShape.Theme;
}

/// <summary>
/// Colors for the HUD overlay and the tray icon. Picked in Settings (config "Theme"). Doesn't style the
/// Settings window itself. Dark is the original look.
/// </summary>
internal sealed record HudTheme
{
    public required string Name { get; init; }

    // ---- HUD -----------------------------------------------------------------------------
    /// <summary>The theme's own shape, used while the Shape setting is "Theme's own".</summary>
    public HudShape Shape { get; init; } = HudShape.Pill;
    public required Color PanelFill { get; init; }
    public required Color PanelBorder { get; init; }
    public required Color Track { get; init; }
    public required Color Tick { get; init; }
    public required Color Thumb { get; init; }
    /// <summary>The percentages. Its alpha is replaced: the attenuated side fades out.</summary>
    public required Color ValueText { get; init; }
    public required Color DetailText { get; init; }
    /// <summary>Accent when neither side leads (balance 0), and for neutral HUD titles.</summary>
    public required Color Neutral { get; init; }
    /// <summary>HUD title accents: Master Volume / button assigned, paused / errors, resumed.</summary>
    public required Color MasterAccent { get; init; }
    /// <summary>App Volume mode (HUD title and tray knob), so it doesn't look like Master Volume.</summary>
    public required Color AppAccent { get; init; }
    /// <summary>GrooveBox mode (HUD and tray knob).</summary>
    public required Color GrooveAccent { get; init; }
    public required Color AlertAccent { get; init; }
    public required Color ActiveAccent { get; init; }
    /// <summary>
    /// Game and Chat colors used while the user hasn't picked their own (config still holds the app
    /// defaults). A user-picked color always wins.
    /// </summary>
    public required Color DefaultGame { get; init; }
    public required Color DefaultChat { get; init; }

    // ---- Optional effects (off by default, so the original themes draw exactly as before) ----
    /// <summary>Second panel color: the fill becomes a gradient from PanelFill to this.</summary>
    public Color? PanelFill2 { get; init; }
    /// <summary>Gradient runs left to right instead of top to bottom.</summary>
    public bool GradientAcross { get; init; }
    public float BorderWidth { get; init; } = 1f;
    /// <summary>Soft neon halo around the border.</summary>
    public Color? BorderGlow { get; init; }
    /// <summary>Soft drop shadow under the panel.</summary>
    public Color? Shadow { get; init; }
    /// <summary>Wooden end cheeks in this base color, with grain, like the sides of an old hi-fi receiver.</summary>
    public Color? WoodTrim { get; init; }
    /// <summary>Horizontal CRT lines over the whole panel.</summary>
    public Color? Scanlines { get; init; }
    /// <summary>Two offset copies behind the numbers and titles (chromatic "glitch").</summary>
    public Color? GlitchA { get; init; }
    public Color? GlitchB { get; init; }
    public HudTrackStyle TrackStyle { get; init; } = HudTrackStyle.Line;
    public float TrackWidth { get; init; } = 6f;
    /// <summary>Outline for the thumb at center, where it has no accent ring (for light panels).</summary>
    public Color? ThumbOutline { get; init; }
    public string FontFamily { get; init; } = "Segoe UI";
    /// <summary>GAME / CHAT label size in logical pixels (some fonts run small).</summary>
    public float LabelFontSize { get; init; } = 10.5f;
    public string NumberFontFamily { get; init; } = "Segoe UI";
    public FontStyle NumberFontStyle { get; init; } = FontStyle.Bold;
    /// <summary>Evens out fonts that run large or small for their point size.</summary>
    public float FontScale { get; init; } = 1f;

    /// <summary>Text in the theme's font, <paramref name="size"/> pixels before <see cref="FontScale"/>.</summary>
    public Font TextFont(float size, FontStyle style) => HudFonts.Create(FontFamily, size * FontScale, style);
    public Font NumberFont(float size) => HudFonts.Create(NumberFontFamily, size * FontScale, NumberFontStyle);

    /// <summary>Logical pixels kept clear around the panel for the glow or shadow.</summary>
    public float Margin => Shadow is not null ? 6f : BorderGlow is not null ? 3f : 0f;

    /// <summary>This theme with the Font setting applied; "Theme" or an unknown name keeps the theme's own.</summary>
    public HudTheme WithFont(string? name) => HudFonts.Find(name) is not { } font ? this : this with
    {
        FontFamily = font.Family,
        NumberFontFamily = font.Family,
        NumberFontStyle = FontStyle.Bold,
        FontScale = font.Scale,
        LabelFontSize = font.LabelSize,
    };

    /// <summary>This theme with the Shape setting applied.</summary>
    public HudTheme WithShape(HudShape shape) => shape == HudShape.Theme ? this : this with { Shape = shape };

    /// <summary>This theme with the panel fill at the given opacity (percent); text and accents stay solid.</summary>
    public HudTheme WithOpacity(int percent)
    {
        int alpha = (int)Math.Round(255 * Math.Clamp(percent, 20, 100) / 100.0);
        return this with
        {
            PanelFill = Color.FromArgb(alpha, PanelFill),
            PanelFill2 = PanelFill2 is Color c ? Color.FromArgb(alpha, c) : null,
        };
    }

    // ---- Tray icon -----------------------------------------------------------------------
    public required Color IconFill { get; init; }
    public required Color IconRing { get; init; }
    public required Color IconRingMaster { get; init; }
    public required Color IconRingBypassed { get; init; }
    /// <summary>Pointer at balance 0 (off center it takes the Game or Chat color).</summary>
    public required Color IconPointer { get; init; }
    public required Color IconPointerMaster { get; init; }
    public required Color IconPointerBypassed { get; init; }

    /// <summary>The Game color to draw: the config's, unless it is still the app default.</summary>
    public Color Game(string configColor) => Resolve(configColor, AppConfig.DefaultGameColor, DefaultGame);
    public Color Chat(string configColor) => Resolve(configColor, AppConfig.DefaultChatColor, DefaultChat);

    public static bool IsDefaultColor(string configColor, string appDefault) =>
        string.Equals(configColor?.Trim(), appDefault, StringComparison.OrdinalIgnoreCase);

    private static Color Resolve(string configColor, string appDefault, Color themeDefault) =>
        IsDefaultColor(configColor, appDefault) ? themeDefault : ColorText.Parse(configColor, appDefault);

    // ---- Presets -------------------------------------------------------------------------

    private static readonly Color DarkMaster = Color.FromArgb(255, 61, 220, 151);

    /// <summary>The original look, value for value.</summary>
    public static HudTheme Dark { get; } = new()
    {
        Name = "Dark",
        PanelFill = Color.FromArgb(222, 16, 16, 20),
        PanelBorder = Color.FromArgb(46, 255, 255, 255),
        Track = Color.FromArgb(60, 255, 255, 255),
        Tick = Color.FromArgb(150, 255, 255, 255),
        Thumb = Color.White,
        ValueText = Color.FromArgb(255, 255, 255, 255),
        DetailText = Color.FromArgb(215, 255, 255, 255),
        Neutral = Color.White,
        MasterAccent = DarkMaster,
        AppAccent = Color.FromArgb(255, 255, 176, 64),
        GrooveAccent = Color.FromArgb(255, 110, 168, 255),
        AlertAccent = Color.FromArgb(255, 240, 90, 90),
        ActiveAccent = Color.FromArgb(255, 110, 220, 140),
        DefaultGame = ColorText.Parse(AppConfig.DefaultGameColor, AppConfig.DefaultGameColor),
        DefaultChat = ColorText.Parse(AppConfig.DefaultChatColor, AppConfig.DefaultChatColor),
        IconFill = Color.FromArgb(255, 30, 30, 36),
        IconRing = Color.FromArgb(255, 235, 235, 240),
        IconRingMaster = DarkMaster,
        IconRingBypassed = Color.FromArgb(255, 120, 120, 120),
        IconPointer = Color.White,
        IconPointerMaster = DarkMaster,
        IconPointerBypassed = Color.FromArgb(255, 120, 120, 120),
    };

    /// <summary>Near-white pill, dark text, deeper accents so they read on white (all ≥ 4.5:1).</summary>
    public static HudTheme Light { get; } = new()
    {
        Name = "Light",
        PanelFill = Color.FromArgb(240, 248, 248, 250),
        PanelBorder = Color.FromArgb(70, 0, 0, 0),
        Track = Color.FromArgb(45, 0, 0, 0),
        Tick = Color.FromArgb(140, 0, 0, 0),
        Thumb = Color.FromArgb(255, 43, 43, 51),
        ValueText = Color.FromArgb(255, 20, 20, 24),
        DetailText = Color.FromArgb(255, 60, 60, 68),
        Neutral = Color.FromArgb(255, 31, 31, 36),
        MasterAccent = Color.FromArgb(255, 10, 127, 85),
        AppAccent = Color.FromArgb(255, 168, 84, 0),
        GrooveAccent = Color.FromArgb(255, 25, 88, 200),
        AlertAccent = Color.FromArgb(255, 198, 40, 40),
        ActiveAccent = Color.FromArgb(255, 46, 125, 50),
        DefaultGame = Color.FromArgb(255, 0, 121, 124),   // #00797C
        DefaultChat = Color.FromArgb(255, 123, 47, 190),  // #7B2FBE, already dark enough
        IconFill = Color.FromArgb(255, 244, 244, 246),
        IconRing = Color.FromArgb(255, 42, 42, 48),
        IconRingMaster = Color.FromArgb(255, 10, 127, 85),
        IconRingBypassed = Color.FromArgb(255, 150, 150, 150),
        IconPointer = Color.FromArgb(255, 42, 42, 48),
        IconPointerMaster = Color.FromArgb(255, 10, 127, 85),
        IconPointerBypassed = Color.FromArgb(255, 150, 150, 150),
    };

    /// <summary>Opaque black, white border and text, bright accents.</summary>
    public static HudTheme HighContrast { get; } = new()
    {
        Name = "High Contrast",
        PanelFill = Color.FromArgb(255, 0, 0, 0),
        PanelBorder = Color.FromArgb(255, 255, 255, 255),
        Track = Color.FromArgb(255, 110, 110, 110),
        Tick = Color.FromArgb(255, 255, 255, 255),
        Thumb = Color.White,
        ValueText = Color.FromArgb(255, 255, 255, 255),
        DetailText = Color.FromArgb(255, 255, 255, 255),
        Neutral = Color.White,
        MasterAccent = Color.FromArgb(255, 0, 255, 128),
        AppAccent = Color.FromArgb(255, 255, 200, 0),
        GrooveAccent = Color.FromArgb(255, 120, 180, 255),
        AlertAccent = Color.FromArgb(255, 255, 96, 96),
        ActiveAccent = Color.FromArgb(255, 140, 255, 140),
        DefaultGame = Color.FromArgb(255, 0, 229, 232),   // #00E5E8
        DefaultChat = Color.FromArgb(255, 199, 125, 255), // #C77DFF
        IconFill = Color.FromArgb(255, 0, 0, 0),
        IconRing = Color.FromArgb(255, 255, 255, 255),
        IconRingMaster = Color.FromArgb(255, 0, 255, 128),
        IconRingBypassed = Color.FromArgb(255, 160, 160, 160),
        IconPointer = Color.White,
        IconPointerMaster = Color.FromArgb(255, 0, 255, 128),
        IconPointerBypassed = Color.FromArgb(255, 160, 160, 160),
    };

    private static readonly Color NeonCyan = Color.FromArgb(255, 0, 240, 255);
    private static readonly Color NeonGreen = Color.FromArgb(255, 57, 255, 20);

    /// <summary>Cyberpunk: near-black, cut corners, glowing cyan border, cyan / magenta, wide techno type, scanlines.</summary>
    public static HudTheme Neon { get; } = new HudTheme()
    {
        Name = "Neon",
        Shape = HudShape.Cut,
        PanelFill = Color.FromArgb(238, 8, 6, 16),
        PanelBorder = NeonCyan,
        BorderWidth = 1.5f,
        BorderGlow = Color.FromArgb(110, 0, 240, 255),
        Scanlines = Color.FromArgb(40, 0, 0, 0),
        Track = Color.FromArgb(60, 0, 240, 255),
        Tick = Color.FromArgb(200, 0, 240, 255),
        Thumb = Color.FromArgb(255, 230, 255, 255),
        ValueText = Color.FromArgb(255, 230, 255, 255),
        DetailText = Color.FromArgb(255, 150, 245, 255),
        Neutral = NeonCyan,
        MasterAccent = NeonGreen,
        AppAccent = Color.FromArgb(255, 255, 145, 0),
        GrooveAccent = Color.FromArgb(255, 90, 140, 255),
        AlertAccent = Color.FromArgb(255, 255, 60, 110),
        ActiveAccent = NeonGreen,
        DefaultGame = NeonCyan,                           // #00F0FF
        DefaultChat = Color.FromArgb(255, 255, 43, 214),  // #FF2BD6
        IconFill = Color.FromArgb(255, 8, 6, 16),
        IconRing = NeonCyan,
        IconRingMaster = NeonGreen,
        IconRingBypassed = Color.FromArgb(255, 110, 110, 125),
        IconPointer = Color.FromArgb(255, 230, 255, 255),
        IconPointerMaster = NeonGreen,
        IconPointerBypassed = Color.FromArgb(255, 110, 110, 125),
    }.WithFont("Audiowide");

    /// <summary>Cyberpunk, the other way: purple-to-magenta gradient, yellow / cyan, pink-and-cyan glitch text.</summary>
    public static HudTheme Synthwave { get; } = new HudTheme()
    {
        Name = "Synthwave",
        Shape = HudShape.Rounded,
        PanelFill = Color.FromArgb(240, 30, 8, 60),
        PanelFill2 = Color.FromArgb(240, 92, 14, 96),
        GradientAcross = true,
        PanelBorder = Color.FromArgb(150, 255, 110, 220),
        GlitchA = Color.FromArgb(120, 255, 0, 170),
        GlitchB = Color.FromArgb(120, 0, 230, 255),
        Track = Color.FromArgb(70, 255, 255, 255),
        Tick = Color.FromArgb(170, 255, 255, 255),
        Thumb = Color.White,
        ValueText = Color.FromArgb(255, 255, 255, 255),
        DetailText = Color.FromArgb(235, 255, 225, 250),
        Neutral = Color.White,
        MasterAccent = Color.FromArgb(255, 54, 249, 246),
        AppAccent = Color.FromArgb(255, 255, 122, 69),
        GrooveAccent = Color.FromArgb(255, 178, 255, 102),
        AlertAccent = Color.FromArgb(255, 255, 150, 150),
        ActiveAccent = Color.FromArgb(255, 255, 214, 10),
        DefaultGame = Color.FromArgb(255, 255, 214, 10),  // #FFD60A
        DefaultChat = Color.FromArgb(255, 54, 249, 246),  // #36F9F6
        IconFill = Color.FromArgb(255, 60, 12, 84),
        IconRing = Color.FromArgb(255, 255, 110, 220),
        IconRingMaster = Color.FromArgb(255, 54, 249, 246),
        IconRingBypassed = Color.FromArgb(255, 120, 110, 130),
        IconPointer = Color.White,
        IconPointerMaster = Color.FromArgb(255, 54, 249, 246),
        IconPointerBypassed = Color.FromArgb(255, 120, 110, 130),
    }.WithFont("Righteous");

    private static readonly Color LcdInk = Color.FromArgb(255, 28, 36, 16);

    /// <summary>Olive LCD with dark "ink", a segmented bar and square corners. Colors are dark ink shades.</summary>
    public static HudTheme RetroLcd { get; } = new HudTheme()
    {
        Name = "Retro LCD",
        Shape = HudShape.Square,
        PanelFill = Color.FromArgb(255, 176, 190, 124),
        PanelFill2 = Color.FromArgb(255, 160, 175, 108),
        PanelBorder = Color.FromArgb(255, 52, 60, 34),
        BorderWidth = 2f,
        TrackStyle = HudTrackStyle.Blocks,
        Track = Color.FromArgb(40, 28, 36, 16),          // unlit segments
        Tick = Color.FromArgb(150, 28, 36, 16),
        Thumb = LcdInk,
        ValueText = LcdInk,
        DetailText = Color.FromArgb(255, 40, 50, 24),
        Neutral = LcdInk,
        MasterAccent = Color.FromArgb(255, 18, 72, 28),
        AppAccent = Color.FromArgb(255, 110, 58, 8),
        GrooveAccent = Color.FromArgb(255, 24, 36, 110),
        AlertAccent = Color.FromArgb(255, 128, 20, 16),
        ActiveAccent = Color.FromArgb(255, 18, 72, 28),
        DefaultGame = Color.FromArgb(255, 16, 64, 74),    // #10404A
        DefaultChat = Color.FromArgb(255, 84, 24, 84),    // #541854
        IconFill = Color.FromArgb(255, 176, 190, 124),
        IconRing = Color.FromArgb(255, 40, 48, 24),
        IconRingMaster = Color.FromArgb(255, 18, 72, 28),
        IconRingBypassed = Color.FromArgb(255, 110, 118, 90),
        IconPointer = LcdInk,
        IconPointerMaster = Color.FromArgb(255, 18, 72, 28),
        IconPointerBypassed = Color.FromArgb(255, 110, 118, 90),
    }.WithFont("Press Start 2P");

    private static readonly Color Phosphor = Color.FromArgb(255, 51, 255, 102);

    /// <summary>Green phosphor on black: VT323 type, segmented bar, square corners, faint scanlines. Chat is amber.</summary>
    public static HudTheme Terminal { get; } = new HudTheme()
    {
        Name = "Terminal",
        Shape = HudShape.Square,
        PanelFill = Color.FromArgb(242, 4, 10, 4),
        PanelBorder = Color.FromArgb(160, 51, 255, 102),
        Scanlines = Color.FromArgb(50, 0, 0, 0),
        TrackStyle = HudTrackStyle.Blocks,
        Track = Color.FromArgb(45, 51, 255, 102),
        Tick = Color.FromArgb(170, 51, 255, 102),
        Thumb = Phosphor,
        ValueText = Phosphor,
        DetailText = Color.FromArgb(230, 51, 255, 102),
        Neutral = Phosphor,
        MasterAccent = Color.FromArgb(255, 110, 255, 255),
        AppAccent = Color.FromArgb(255, 255, 110, 255),
        GrooveAccent = Color.FromArgb(255, 130, 170, 255),
        AlertAccent = Color.FromArgb(255, 255, 90, 90),
        ActiveAccent = Phosphor,
        DefaultGame = Phosphor,                           // #33FF66
        DefaultChat = Color.FromArgb(255, 255, 176, 0),   // #FFB000
        IconFill = Color.FromArgb(255, 4, 10, 4),
        IconRing = Phosphor,
        IconRingMaster = Color.FromArgb(255, 110, 255, 255),
        IconRingBypassed = Color.FromArgb(255, 90, 110, 90),
        IconPointer = Phosphor,
        IconPointerMaster = Color.FromArgb(255, 110, 255, 255),
        IconPointerBypassed = Color.FromArgb(255, 90, 110, 90),
    }.WithFont("VT323");

    /// <summary>Translucent white with a soft shadow, thin track and light numbers.</summary>
    public static HudTheme FrostedGlass { get; } = new()
    {
        Name = "Frosted Glass",
        Shape = HudShape.Rounded,
        PanelFill = Color.FromArgb(215, 252, 252, 255),
        PanelFill2 = Color.FromArgb(200, 232, 236, 244),
        PanelBorder = Color.FromArgb(200, 255, 255, 255),
        Shadow = Color.FromArgb(70, 0, 0, 0),
        Track = Color.FromArgb(40, 0, 0, 0),
        TrackWidth = 3f,
        Tick = Color.FromArgb(110, 0, 0, 0),
        Thumb = Color.White,
        ThumbOutline = Color.FromArgb(110, 0, 0, 0),
        ValueText = Color.FromArgb(255, 22, 22, 30),
        DetailText = Color.FromArgb(255, 55, 55, 66),
        Neutral = Color.FromArgb(255, 40, 40, 48),
        MasterAccent = Color.FromArgb(255, 10, 120, 80),
        AppAccent = Color.FromArgb(255, 168, 84, 0),
        GrooveAccent = Color.FromArgb(255, 20, 80, 185),
        AlertAccent = Color.FromArgb(255, 190, 36, 36),
        ActiveAccent = Color.FromArgb(255, 40, 118, 46),
        DefaultGame = Color.FromArgb(255, 0, 112, 115),   // #007073
        DefaultChat = Color.FromArgb(255, 112, 40, 176),  // #7028B0
        NumberFontFamily = "Segoe UI Semilight",
        NumberFontStyle = FontStyle.Regular,
        IconFill = Color.FromArgb(255, 240, 242, 246),
        IconRing = Color.FromArgb(255, 110, 114, 125),
        IconRingMaster = Color.FromArgb(255, 10, 120, 80),
        IconRingBypassed = Color.FromArgb(255, 170, 170, 170),
        IconPointer = Color.FromArgb(255, 40, 40, 48),
        IconPointerMaster = Color.FromArgb(255, 10, 120, 80),
        IconPointerBypassed = Color.FromArgb(255, 170, 170, 170),
    };

    private static readonly Color Aluminum = Color.FromArgb(255, 226, 221, 212);
    private static readonly Color Sage = Color.FromArgb(255, 150, 200, 140);

    /// <summary>Black metal faceplate between walnut end cheeks, with warm brass and cool steel accents.</summary>
    public static HudTheme Walnut { get; } = new()
    {
        Name = "Walnut",
        Shape = HudShape.Rounded,
        PanelFill = Color.FromArgb(240, 42, 41, 41),
        PanelFill2 = Color.FromArgb(240, 17, 17, 18),
        PanelBorder = Color.FromArgb(255, 10, 9, 9),
        WoodTrim = Color.FromArgb(255, 112, 70, 42),
        Track = Color.FromArgb(55, 255, 244, 228),
        TrackWidth = 5f,
        Tick = Color.FromArgb(150, 255, 244, 228),
        Thumb = Aluminum,
        ValueText = Color.FromArgb(255, 245, 239, 230),
        DetailText = Color.FromArgb(225, 245, 239, 230),
        Neutral = Color.FromArgb(255, 245, 239, 230),
        MasterAccent = Sage,
        AppAccent = Color.FromArgb(255, 238, 138, 92),
        GrooveAccent = Color.FromArgb(255, 170, 170, 245),
        AlertAccent = Color.FromArgb(255, 245, 110, 100),
        ActiveAccent = Sage,
        DefaultGame = Color.FromArgb(255, 230, 172, 88),  // #E6AC58
        DefaultChat = Color.FromArgb(255, 136, 186, 212), // #88BAD4
        IconFill = Color.FromArgb(255, 26, 25, 25),
        IconRing = Color.FromArgb(255, 176, 116, 72),
        IconRingMaster = Sage,
        IconRingBypassed = Color.FromArgb(255, 120, 116, 112),
        IconPointer = Aluminum,
        IconPointerMaster = Sage,
        IconPointerBypassed = Color.FromArgb(255, 120, 116, 112),
    };

    public static IReadOnlyList<HudTheme> All { get; } = new[]
    {
        Dark, Light, HighContrast, Neon, Synthwave, RetroLcd, Terminal, FrostedGlass, Walnut,
    };

    /// <summary>The theme with this name (case and spaces ignored), or Dark.</summary>
    public static HudTheme Find(string? name)
    {
        string key = Squash(name);
        return All.FirstOrDefault(t => Squash(t.Name) == key) ?? Dark;
    }

    private static string Squash(string? s) => (s ?? "").Replace(" ", "").ToUpperInvariant();

    public override string ToString() => Name;
}
