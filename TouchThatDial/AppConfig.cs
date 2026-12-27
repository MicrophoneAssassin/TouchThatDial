using System.Text.Json;
using System.Text.Json.Serialization;

namespace TouchThatDial;

/// <summary>
/// What the dial controls. A new mode added here shows up in the Dial Mode menu automatically, and in the cycle and
/// the Mode Picker too unless <see cref="DialModes.Default"/> leaves it out.
/// </summary>
public enum DialMode
{
    /// <summary>Game / Chat crossfade.</summary>
    ChatMix,
    /// <summary>Windows master volume.</summary>
    Master,
    /// <summary>Default microphone (capture device) volume.</summary>
    Mic,
    /// <summary>Scrub the foreground video / music player (YouTube, VLC).</summary>
    Media,
    /// <summary>Volume of the foreground app only (its Windows Volume Mixer slider).</summary>
    App,
    /// <summary>Choose the Windows default output device.</summary>
    Output,
    /// <summary>The low-pass filter in Four on the Floor, a separate groovebox app. Off until ticked in Settings.</summary>
    GrooveBox,
    /// <summary>The second panel of the Statsquatch strip, a separate app. Off until ticked in Settings.</summary>
    Statsquatch,
}

internal static class DialModes
{
    public static IReadOnlyList<DialMode> All { get; } = Enum.GetValues<DialMode>();

    /// <summary>
    /// The modes the cycle and the Mode Picker offer when config.json doesn't list any: all but GrooveBox and
    /// Statsquatch, which are only useful with their own apps installed.
    /// </summary>
    public static IReadOnlyList<DialMode> Default { get; } = All.Where(m => m is not (DialMode.GrooveBox or DialMode.Statsquatch)).ToList();

    /// <summary>The modes a CycleModes / PickerModes setting stands for.</summary>
    public static IReadOnlyList<DialMode> Resolve(List<DialMode>? saved) => saved is { Count: > 0 } ? saved : Default;

    public static string Name(DialMode mode) => mode switch
    {
        DialMode.ChatMix => "ChatMix (Game / Chat)",
        DialMode.Master => "Master Volume",
        DialMode.Mic => "Mic Volume",
        DialMode.Media => "Media Scrub",
        DialMode.App => "App Volume",
        DialMode.Output => "Audio Output",
        DialMode.GrooveBox => "GrooveBox",
        DialMode.Statsquatch => "Statsquatch",
        _ => mode.ToString(),
    };
}

/// <summary>How the dial changes master volume while in Master mode.</summary>
public enum MasterVolumeMethod
{
    /// <summary>Let the key through untouched so Windows changes master volume (with its own flyout).</summary>
    PassThrough,
    /// <summary>Swallow the key and change the default device's master volume directly (shows the HUD).</summary>
    Direct,
}

/// <summary>What a dial button does when pressed.</summary>
public enum ButtonAction
{
    /// <summary>Step to the next mode in CycleModes, wrapping around.</summary>
    CycleMode,
    /// <summary>Switch to ChatMix mode.</summary>
    ChatMixMode,
    /// <summary>Switch to Master Volume mode.</summary>
    MasterMode,
    /// <summary>Master Volume mode only while the button is held.</summary>
    HoldForMaster,
    /// <summary>
    /// Hold the button and turn the dial to pick a mode; release to confirm. If the device only sends a
    /// quick tap, the picker stays open instead: turn to pick, then tap again (or press the wheel) to confirm.
    /// </summary>
    ModePicker,
    /// <summary>Click on / click off: while on, the dial changes the volume of Spotify and browsers (YouTube), whichever is playing, in every mode, until a mode is chosen.</summary>
    ToggleSpotify,
    /// <summary>Pause / resume the hook (works while paused too).</summary>
    TogglePause,
    /// <summary>Reset the ChatMix balance to center (100% / 100%).</summary>
    ResetBalance,
    /// <summary>Old name for CycleMode, still accepted in config.json and converted on load.</summary>
    ToggleMode,
}

/// <summary>What pressing the wheel (the Volume Mute key) does.</summary>
public enum WheelPressAction
{
    /// <summary>
    /// Step to the next dial mode. In Media Scrub, go to Master Volume and back instead, if a button can switch modes.
    /// </summary>
    CycleMode,
    /// <summary>ChatMix: reset the balance to center. Master Volume: mute, handled by Windows.</summary>
    ResetBalance,
    /// <summary>Leave the Mute key to Windows in every mode (for keyboards with a separate mute key).</summary>
    PassThrough,
}

/// <summary>A key sent by one of the dial's buttons, e.g. { "Key": "F13", "Action": "CycleMode" }.</summary>
public sealed class ButtonBinding
{
    public string Key { get; set; } = "";
    public ButtonAction Action { get; set; } = ButtonAction.CycleMode;

    /// <summary>
    /// Match only keys delivered as injected input, which is how Windows delivers the D100H's keys.
    /// Lets a dial button that sends e.g. Ctrl+C switch modes while Ctrl+C on the keyboard still copies.
    /// Set automatically when a button is assigned from the tray menu.
    /// </summary>
    public bool DialOnly { get; set; }

    public static string Describe(ButtonAction action) => action switch
    {
        ButtonAction.CycleMode or ButtonAction.ToggleMode => "Cycle Dial Mode",
        ButtonAction.ChatMixMode => "ChatMix mode",
        ButtonAction.MasterMode => "Master Volume mode",
        ButtonAction.HoldForMaster => "Hold for Master Volume",
        ButtonAction.ModePicker => "Mode Picker (hold + turn)",
        ButtonAction.ToggleSpotify => "Spotify / YouTube (click on / off)",
        ButtonAction.TogglePause => "Pause / Bypass Hook",
        ButtonAction.ResetBalance => "Reset to Center",
        _ => action.ToString(),
    };
}

/// <summary>
/// Two dial buttons pressed together (within ChordWindowMs of each other), e.g.
/// { "KeyA": "Ctrl+C", "KeyB": "Ctrl+V", "Action": "ResetBalance", "DialOnly": true }.
/// Both keys are swallowed while the chord is configured. Only one-shot actions work here
/// (CycleMode, ChatMixMode, MasterMode, TogglePause, ResetBalance).
/// </summary>
public sealed class ChordBinding
{
    public string KeyA { get; set; } = "";
    public string KeyB { get; set; } = "";
    public ButtonAction Action { get; set; } = ButtonAction.ResetBalance;
    public bool DialOnly { get; set; }
}

/// <summary>User-editable settings, stored in %APPDATA%\TouchThatDial\config.json.</summary>
public sealed class AppConfig
{
    /// <summary>
    /// Written by 0.0.9 and later. A config.json without it predates the generic defaults, so settings missing
    /// from it are filled in with the D100H ones it used to get (see ConfigStore.ParseConfig).
    /// </summary>
    public int ConfigVersion { get; set; } = CurrentConfigVersion;
    public const int CurrentConfigVersion = 1;

    /// <summary>Balance change per dial detent (1-50). Used only when DetentsToFull is not set.</summary>
    public int Step { get; set; } = 5;

    /// <summary>
    /// Dial detents from center to 100% Game or 100% Chat (1-200). Set it from Settings… → Measure.
    /// null = use Step instead.
    /// </summary>
    public int? DetentsToFull { get; set; }

    /// <summary>ChatMix colors as #RRGGBB: the Game side and the Chat side of the HUD and tray icon.</summary>
    public string GameColor { get; set; } = DefaultGameColor;
    public string ChatColor { get; set; } = DefaultChatColor;

    public const string DefaultGameColor = "#00A5A8";
    public const string DefaultChatColor = "#7B2FBE";

    /// <summary>
    /// Look of the HUD and tray icon: any HudTheme name (Dark, Light, High Contrast, Neon, …). Unknown = Dark.
    /// While GameColor / ChatColor are still the defaults above, the theme picks its own matching pair.
    /// </summary>
    public string Theme { get; set; } = HudTheme.Dark.Name;

    /// <summary>HUD outline: Theme (the theme's own), Pill, Rounded, Square or Cut. Unknown = Theme.</summary>
    public string Shape { get; set; } = nameof(HudShape.Theme);

    /// <summary>HUD font: Theme (the theme's own) or a name from the Settings list. Unknown = Theme.</summary>
    public string Font { get; set; } = HudFonts.ThemeDefault;

    /// <summary>Look of the Settings window and tray menu: System (follow Windows), Light or Dark.</summary>
    public string AppTheme { get; set; } = nameof(AppThemeMode.System);

    /// <summary>How solid the HUD panel is, in percent (20-100). The themes used to sit around 87%.</summary>
    public int HudOpacity { get; set; } = DefaultHudOpacity;
    public const int DefaultHudOpacity = 90;

    /// <summary>Balance change per detent, possibly fractional (e.g. 100 / 30 detents = 3.33).</summary>
    [JsonIgnore]
    public double StepSize => DetentsToFull is int d ? 100.0 / d : Step;

    /// <summary>Flip the dial direction (Volume Up shifts toward Game instead of Chat).</summary>
    public bool InvertDirection { get; set; }

    /// <summary>Process names (without .exe) whose audio is treated as Chat.</summary>
    public List<string> ChatProcesses { get; set; } = new()
    {
        "Discord", "DiscordPTB", "DiscordCanary", "ms-teams", "Teams", "Zoom", "Slack", "Mumble", "TeamSpeak", "ts3client_win64",
    };

    /// <summary>Process names never treated as Game in Auto mode.</summary>
    public List<string> IgnoreProcesses { get; set; } = new()
    {
        "explorer", "svchost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SystemSettings", "audiodg",
    };

    /// <summary>
    /// Volume of Discord's message sounds while another app is in front, in percent of their usual level (0-100).
    /// Voice chat isn't affected. 100 (the default) = leave them alone.
    /// </summary>
    public int DiscordBackgroundVolume { get; set; } = 100;

    /// <summary>Single process to treat as Game. Empty / null = "All Other Apps (Auto)".</summary>
    public string? GameProcess { get; set; }

    /// <summary>Global hotkey that toggles Pause / Bypass Hook. Empty disables it.</summary>
    public string BypassHotkey { get; set; } = "Ctrl+Alt+M";

    /// <summary>
    /// Buttons and what they do. Assign them from the tray menu (Dial Buttons → Assign…). Empty by default: even a
    /// dial-only Ctrl+V would catch the Ctrl+V that clipboard and password managers inject.
    /// </summary>
    public List<ButtonBinding> ButtonBindings { get; set; } = new();

    /// <summary>The button assignments of the Ulanzi D100H preset.</summary>
    public static List<ButtonBinding> D100HButtons() => new()
    {
        // The D100H's Redo button (Ctrl+Y): hold it and turn the dial to pick a mode.
        new ButtonBinding { Key = "Ctrl+Y", Action = ButtonAction.ModePicker, DialOnly = true },
        // The D100H's top-left side button (Ctrl+V): ChatMix balance back to center.
        new ButtonBinding { Key = "Ctrl+V", Action = ButtonAction.ResetBalance, DialOnly = true },
        // The D100H's lower-right side button (Ctrl+Z): Spotify / YouTube volume on and off.
        new ButtonBinding { Key = "Ctrl+Z", Action = ButtonAction.ToggleSpotify, DialOnly = true },
    };

    /// <summary>Key that switches modes for keyboard volume keys (first-run "Volume keys on a keyboard").</summary>
    public const string KeyboardModeSwitchKey = "Scroll";

    /// <summary>Keyboard volume keys: Mute stays with Windows, Scroll Lock cycles the dial mode.</summary>
    public void ApplyKeyboardPreset()
    {
        WheelPress = WheelPressAction.PassThrough;
        if (!ButtonBindings.Any(b => b.Action == ButtonAction.CycleMode))
            ButtonBindings.Add(new ButtonBinding { Key = KeyboardModeSwitchKey, Action = ButtonAction.CycleMode, DialOnly = false });
    }

    /// <summary>DialShortcutMaxGapMs in the Ulanzi D100H preset.</summary>
    public const int D100HShortcutGapMs = 35;

    /// <summary>Sets up the D100H's side buttons, replacing every button assignment and combo.</summary>
    public void ApplyD100HPreset()
    {
        ButtonBindings = D100HButtons();
        ChordBindings = new();
        if (DialShortcutMaxGapMs == 0) DialShortcutMaxGapMs = D100HShortcutGapMs;
    }

    /// <summary>Two-button combos (Dial Buttons → Assign: Reset to Center (2 buttons)…).</summary>
    public List<ChordBinding> ChordBindings { get; set; } = new();

    /// <summary>Both buttons of a chord must go down within this many milliseconds (50-2000).</summary>
    public int ChordWindowMs { get; set; } = 400;

    /// <summary>
    /// A Ctrl/Alt/Shift/Win shortcut counts as coming from the dial (not the keyboard) when its key follows the
    /// modifier within this many ms (0-200). 0 (the default) = off; the D100H preset uses 35, because its side
    /// buttons take ~16 ms and people take far longer.
    /// </summary>
    public int DialShortcutMaxGapMs { get; set; }

    /// <summary>
    /// Modes a CycleMode button steps through, in order. null (the default) = every mode except GrooveBox and Statsquatch
    /// (<see cref="DialModes.Default"/>), so modes added in future versions can join the cycle automatically.
    /// </summary>
    public List<DialMode>? CycleModes { get; set; }

    /// <summary>Modes the Mode Picker lists, in order. null (the default) = every mode except GrooveBox and Statsquatch.</summary>
    public List<DialMode>? PickerModes { get; set; }

    /// <summary>
    /// Go back to the default mode (ChatMix while in a Discord voice chat, else Master Volume) and switch Spotify / YouTube off
    /// once the dial has been left alone this many
    /// seconds (0-86400). 0 (the default) = stay in whatever mode was chosen. GrooveBox mode never counts as left alone
    /// while Four on the Floor is in front, and the dial never leaves Media Scrub by itself.
    /// </summary>
    public int MasterAfterIdleSeconds { get; set; }

    /// <summary>Also treat Shift + turn as Master Volume (off by default; the dial buttons replace it).</summary>
    public bool ShiftForMasterVolume { get; set; }

    /// <summary>What pressing the knob (Mute) does: CycleMode (default), ResetBalance or PassThrough.</summary>
    public WheelPressAction WheelPress { get; set; } = WheelPressAction.CycleMode;

    /// <summary>PassThrough (Windows does it, with its flyout) or Direct (this app does it, with its HUD).</summary>
    public MasterVolumeMethod MasterVolumeMethod { get; set; } = MasterVolumeMethod.PassThrough;

    /// <summary>Master volume change per detent when MasterVolumeMethod is Direct (1-20 percent).</summary>
    public int MasterVolumeStep { get; set; } = 2;

    public bool ShowHud { get; set; } = true;
    public int HudTimeoutMs { get; set; } = 1500;
    public int HudFadeMs { get; set; } = 250;

    /// <summary>Distance (in logical pixels) between the HUD and the bottom of the primary monitor.</summary>
    public int HudBottomOffset { get; set; } = 140;

    /// <summary>How often new audio sessions are picked up and given the current blend.</summary>
    public int SessionRefreshMs { get; set; } = 2000;

    /// <summary>Also manage sessions on non-default output devices.</summary>
    public bool ScanAllOutputDevices { get; set; }

    /// <summary>Put every app we attenuated back to 100% when the app exits.</summary>
    public bool RestoreVolumesOnExit { get; set; } = true;

    public void Normalize()
    {
        Step = Math.Clamp(Step, 1, 50);
        if (DetentsToFull is int detents) DetentsToFull = Math.Clamp(detents, 1, 200);
        GameColor = ColorText.Format(ColorText.Parse(GameColor, DefaultGameColor));
        ChatColor = ColorText.Format(ColorText.Parse(ChatColor, DefaultChatColor));
        Theme = HudTheme.Find(Theme).Name;
        Shape = HudShapes.Parse(Shape).ToString();
        Font = HudFonts.Find(Font)?.Family ?? HudFonts.ThemeDefault;
        HudOpacity = Math.Clamp(HudOpacity, 20, 100);
        MasterVolumeStep = Math.Clamp(MasterVolumeStep, 1, 20);
        HudTimeoutMs = Math.Clamp(HudTimeoutMs, 250, 10_000);
        HudFadeMs = Math.Clamp(HudFadeMs, 0, 2_000);
        HudBottomOffset = Math.Clamp(HudBottomOffset, 0, 2_000);
        SessionRefreshMs = Math.Clamp(SessionRefreshMs, 500, 60_000);
        ChatProcesses = CleanList(ChatProcesses);
        IgnoreProcesses = CleanList(IgnoreProcesses);
        GameProcess = string.IsNullOrWhiteSpace(GameProcess) ? null : ProcessNames.Normalize(GameProcess);
        BypassHotkey ??= "";
        ButtonBindings = (ButtonBindings ?? new())
            .Where(b => b is not null && !string.IsNullOrWhiteSpace(b.Key))
            .ToList();
        foreach (var b in ButtonBindings)
        {
            if (b.Action == ButtonAction.ToggleMode) b.Action = ButtonAction.CycleMode;
        }
        DiscordBackgroundVolume = Math.Clamp(DiscordBackgroundVolume, 0, 100);
        MasterAfterIdleSeconds = Math.Clamp(MasterAfterIdleSeconds, 0, 86_400);
        ChordWindowMs = Math.Clamp(ChordWindowMs, 50, 2_000);
        DialShortcutMaxGapMs = Math.Clamp(DialShortcutMaxGapMs, 0, 200);
        ChordBindings = (ChordBindings ?? new())
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.KeyA) && !string.IsNullOrWhiteSpace(c.KeyB))
            .ToList();
        CycleModes = CycleModes?.Where(Enum.IsDefined).Distinct().ToList();
        if (CycleModes is { Count: 0 }) CycleModes = null;
        PickerModes = PickerModes?.Where(Enum.IsDefined).Distinct().ToList();
        if (PickerModes is { Count: 0 }) PickerModes = null;
    }

    private static List<string> CleanList(List<string>? list) =>
        (list ?? new List<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(ProcessNames.Normalize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <summary>Runtime state that the app writes itself (kept apart from config.json so we never clobber hand edits).</summary>
public sealed class AppState
{
    public int Balance { get; set; }
}

/// <summary>Reads and writes #RRGGBB colors.</summary>
internal static class ColorText
{
    public static Color Parse(string? text, string fallback)
    {
        if (TryParse(text, out Color color)) return color;
        TryParse(fallback, out color);
        return color;
    }

    public static bool TryParse(string? text, out Color color)
    {
        color = Color.White;
        text = text?.Trim().TrimStart('#');
        if (text is null || text.Length != 6 || !int.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out int rgb))
            return false;
        color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        return true;
    }

    public static string Format(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}

internal static class ProcessNames
{
    public static string Normalize(string name)
    {
        name = name.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    public static bool Contains(IEnumerable<string> list, string name) =>
        list.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
}

internal static class ConfigStore
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TouchThatDial");

    public static string ConfigPath => Path.Combine(Folder, "config.json");
    public static string StatePath => Path.Combine(Folder, "state.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>True when this run created config.json.</summary>
    public static bool IsFirstRun { get; private set; }

    internal static AppConfig ParseConfig(string json)
    {
        var config = JsonSerializer.Deserialize<AppConfig>(json, Options) ?? new AppConfig();

        var documentOptions = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        using var document = JsonDocument.Parse(json, documentOptions);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            var present = document.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!present.Contains(nameof(AppConfig.ConfigVersion)))
            {
                // Written before the defaults became generic: keep the D100H defaults for whatever it leaves out.
                if (!present.Contains(nameof(AppConfig.ButtonBindings))) config.ButtonBindings = AppConfig.D100HButtons();
                if (!present.Contains(nameof(AppConfig.DialShortcutMaxGapMs))) config.DialShortcutMaxGapMs = AppConfig.D100HShortcutGapMs;
            }
        }
        config.ConfigVersion = AppConfig.CurrentConfigVersion;
        config.Normalize();
        return config;
    }

    /// <summary>Loads config.json, creating it with defaults on first run. Returns null (and an error) if it is invalid.</summary>
    public static AppConfig? LoadConfig(out string? error)
    {
        error = null;
        try
        {
            Directory.CreateDirectory(Folder);
            if (!File.Exists(ConfigPath))
            {
                IsFirstRun = true;
                var defaults = new AppConfig();
                defaults.Normalize();
                SaveConfig(defaults);
                return defaults;
            }

            return ParseConfig(File.ReadAllText(ConfigPath));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>Writes config.json. Returns where the old file was copied if it couldn't be read, else null.</summary>
    public static string? SaveConfig(AppConfig config)
    {
        Directory.CreateDirectory(Folder);
        string? backup = BackUpIfBroken(ConfigPath);
        WriteWhole(ConfigPath, JsonSerializer.Serialize(config, Options));
        return backup;
    }

    /// <summary>Writes a new file and swaps it in, so a crash or power cut halfway can't leave a cut-off one.</summary>
    private static void WriteWhole(string path, string text)
    {
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Keeps a copy of a config file with a mistake in it, so saving over it doesn't lose what was there.</summary>
    internal static string? BackUpIfBroken(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            ParseConfig(File.ReadAllText(path));
            return null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            string backup = Path.Combine(Path.GetDirectoryName(path)!,
                $"{Path.GetFileNameWithoutExtension(path)}.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(path, backup, overwrite: true);
            return backup;
        }
    }

    public static AppState LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<AppState>(File.ReadAllText(StatePath), Options) ?? new AppState();
        }
        catch (Exception ex)
        {
            Log.Write("Could not read state.json", ex);
        }
        return new AppState();
    }

    public static void SaveState(AppState state)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            WriteWhole(StatePath, JsonSerializer.Serialize(state, Options));
        }
        catch (Exception ex)
        {
            Log.Write("Could not write state.json", ex);
        }
    }
}

internal static class Log
{
    private static readonly object Gate = new();

    public static void Write(string message, Exception? ex = null)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(ConfigStore.Folder);
                string path = Path.Combine(ConfigStore.Folder, "log.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                    File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{(ex is null ? "" : Environment.NewLine + ex)}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
