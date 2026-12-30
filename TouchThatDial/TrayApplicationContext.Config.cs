using System.ComponentModel;
using System.Diagnostics;

namespace TouchThatDial;

// Saving, reloading and applying config, the theme and the Settings window.
internal sealed partial class TrayApplicationContext
{
    private SettingsForm? _settingsForm;

    /// <summary>Re-reads config.json (so hand edits are kept), changes it, saves it and applies it.</summary>
    private void UpdateConfigOnDisk(Action<AppConfig> change)
    {
        var config = ConfigStore.LoadConfig(out _) ?? _config;
        change(config);
        config.Normalize();
        try
        {
            if (ConfigStore.SaveConfig(config) is { } backup)
            {
                Log.Write($"config.json had an error; kept a copy at {backup}");
                Notify($"config.json had an error and was replaced. Your old file is saved as {Path.GetFileName(backup)}.",
                    ToolTipIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            Log.Write("Saving config failed", ex);
            Notify($"Could not save config.json: {ex.Message}", ToolTipIcon.Warning);
        }
        _config = config;
        ApplySettings(showHotkeyErrors: false);
    }

    private void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        CancelPicker();
        _settingsForm = new SettingsForm(_config, _hook, result =>
        {
            UpdateConfigOnDisk(config =>
            {
                // null = the theme's own color, stored as the app default so later theme changes follow it.
                config.GameColor = result.GameColor is Color game ? ColorText.Format(game) : AppConfig.DefaultGameColor;
                config.ChatColor = result.ChatColor is Color chat ? ColorText.Format(chat) : AppConfig.DefaultChatColor;
                config.DetentsToFull = result.DetentsToFull;
                config.Theme = result.Theme.Name;
                config.Shape = result.Shape.ToString();
                config.Font = result.HudFont;
                config.HudOpacity = result.Opacity;
                config.AppTheme = result.AppTheme.ToString();
                config.CycleModes = result.CycleModes;
                config.PickerModes = result.PickerModes;
                config.ButtonBindings = result.Buttons;
                config.ChordBindings = result.Chords;
                config.WheelPress = result.WheelPress;
                config.MasterAfterIdleSeconds = result.IdleSeconds;
                config.MasterVolumeMethod = result.MasterMethod;
                config.DiscordBackgroundVolume = result.DiscordBackgroundVolume;
                config.DialShortcutMaxGapMs = result.ShortcutGapMs;
            });
            // A mode just taken out of the switcher shouldn't stay active with no way to cycle back to it.
            if (!CycleOrder.Contains(_hook.Mode)) SetMode(CycleOrder[0], announce: true);
            else ShowBalanceHud(force: true);
        },
        preview: (theme, game, chat) =>
        {
            // Unsaved choices show on the tray icon right away; closing the window puts the saved ones back.
            SetTheme(theme, game, chat);
            UpdateIndicators();
        });
        _settingsForm.FormClosed += (_, _) =>
        {
            _settingsForm = null;
            ApplyThemeFromConfig();
            UpdateIndicators();
        };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private void OpenConfig()
    {
        try
        {
            if (!File.Exists(ConfigStore.ConfigPath))
                ConfigStore.SaveConfig(_config);
            try
            {
                Process.Start(new ProcessStartInfo(ConfigStore.ConfigPath) { UseShellExecute = true });
            }
            catch (Win32Exception)
            {
                // No app associated with .json: fall back to Notepad.
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{ConfigStore.ConfigPath}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Log.Write("Opening config.json failed", ex);
            Notify($"Could not open config.json: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private void ReloadConfig()
    {
        var config = ConfigStore.LoadConfig(out string? error);
        if (config is null)
        {
            Notify($"config.json has an error, keeping the current settings.\n{error}", ToolTipIcon.Warning);
            return;
        }
        _config = config;
        if (ApplySettings(showHotkeyErrors: true))
            Notify("Config reloaded.", ToolTipIcon.Info);
    }

    /// <summary>Pushes the current config into every component. Returns false if something needed a warning.</summary>
    private bool ApplySettings(bool showHotkeyErrors)
    {
        _hook.MasterMethod = _config.MasterVolumeMethod;
        _hook.ShiftForMaster = _config.ShiftForMasterVolume;
        _hook.WheelPress = _config.WheelPress;

        _hook.ChordWindowMs = (uint)_config.ChordWindowMs;
        _hook.DialShortcutMaxGapMs = (uint)_config.DialShortcutMaxGapMs;
        var invalid = ApplyBindings();
        if (invalid.Count > 0 && showHotkeyErrors)
            Notify($"Ignoring invalid button key(s): {string.Join(", ", invalid)}", ToolTipIcon.Warning);

        ApplyThemeFromConfig();
        _hud.HoldMs = _config.HudTimeoutMs;
        _hud.FadeMs = _config.HudFadeMs;
        _hud.BottomOffset = _config.HudBottomOffset;

        try
        {
            _mixer.UpdateConfig(_config);
        }
        catch (Exception ex)
        {
            Log.Write("Applying config to the mixer failed", ex);
        }

        if (_pollTimer is not null) _pollTimer.Interval = _config.SessionRefreshMs;

        bool ok = _hotKey.Register(_config.BypassHotkey, out string? hotkeyError);
        _bypassItem.ShortcutKeyDisplayString = ok && !string.IsNullOrWhiteSpace(_config.BypassHotkey) ? _config.BypassHotkey : null;
        if (!ok && showHotkeyErrors)
            Notify($"Bypass hotkey not registered: {hotkeyError}", ToolTipIcon.Warning);

        UpdateIndicators();
        return ok;
    }

    /// <summary>Gives the hook the configured buttons and combos. Returns the ones it can't use.</summary>
    private List<string> ApplyBindings()
    {
        var invalid = new List<string>();

        var buttons = new List<ResolvedBinding>();
        foreach (var b in _config.ButtonBindings)
        {
            if (KeySpec.TryParseButton(b.Key, out uint mods, out int vk))
                buttons.Add(new ResolvedBinding(vk, mods, b.Action, b.DialOnly, b.Key));
            else
                invalid.Add(b.Key);
        }

        var chords = new List<ResolvedChord>();
        foreach (var c in _config.ChordBindings)
        {
            bool oneShot = c.Action is ButtonAction.CycleMode or ButtonAction.ToggleMode or ButtonAction.ChatMixMode
                or ButtonAction.MasterMode or ButtonAction.TogglePause or ButtonAction.ResetBalance;
            if (oneShot && KeySpec.TryParseButton(c.KeyA, out uint modsA, out int vkA)
                        && KeySpec.TryParseButton(c.KeyB, out uint modsB, out int vkB))
                chords.Add(new ResolvedChord(vkA, modsA, vkB, modsB, c.Action, c.DialOnly));
            else
                invalid.Add($"{c.KeyA} + {c.KeyB}");
        }

        _hook.Bindings = buttons;
        _hook.Chords = chords;

        static string Scope(bool dialOnly) => dialOnly ? "/dial" : "/ANY";
        string buttonList = string.Join(", ", buttons.Select(b => $"{b.Spec}{Scope(b.DialOnly)}->{b.Action}"));
        string chordList = string.Join(", ", _config.ChordBindings.Select(c => $"{c.KeyA}+{c.KeyB}{Scope(c.DialOnly)}"));
        Log.Write($"Bindings: [{buttonList}]  Chords: [{chordList}]");
        return invalid;
    }

    private void ApplyThemeFromConfig()
    {
        Ui.SetMode(Ui.ParseMode(_config.AppTheme));
        var theme = HudTheme.Find(_config.Theme).WithShape(HudShapes.Parse(_config.Shape)).WithFont(_config.Font).WithOpacity(_config.HudOpacity);
        SetTheme(theme, theme.Game(_config.GameColor), theme.Chat(_config.ChatColor));
    }

    private static void SetTheme(HudTheme theme, Color game, Color chat)
    {
        HudOverlay.Theme = theme;
        HudOverlay.GameAccent = game;
        HudOverlay.ChatAccent = chat;
        HudOverlay.TrayGame = game == theme.DefaultGame ? HudTheme.Dark.DefaultGame : game;
        HudOverlay.TrayChat = chat == theme.DefaultChat ? HudTheme.Dark.DefaultChat : chat;
    }
}
