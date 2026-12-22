using static TouchThatDial.NativeMethods;

namespace TouchThatDial;

/// <summary>Parses and formats key descriptions like "Ctrl+Alt+M", "F13" or "MediaPlayPause".</summary>
internal static class KeySpec
{
    public static bool TryParse(string? spec, out uint modifiers, out Keys key)
    {
        modifiers = 0;
        key = Keys.None;
        if (string.IsNullOrWhiteSpace(spec)) return false;

        foreach (string raw in spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= MOD_CONTROL; break;
                case "alt": modifiers |= MOD_ALT; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                case "win": case "windows": modifiers |= MOD_WIN; break;
                default:
                    if (key != Keys.None) return false; // two non-modifier keys
                    string token = raw.Length == 1 && char.IsDigit(raw[0]) ? "D" + raw : raw;
                    if (!Enum.TryParse(token, ignoreCase: true, out key)) return false;
                    key &= Keys.KeyCode;
                    break;
            }
        }
        return key != Keys.None;
    }

    /// <summary>Parses the key of a dial button. Volume keys and bare modifiers can't be buttons.</summary>
    public static bool TryParseButton(string? spec, out uint modifiers, out int vk)
    {
        bool parsed = TryParse(spec, out modifiers, out Keys key);
        vk = (int)key;
        return parsed && !IsVolumeKey(vk) && !IsModifierKey(vk);
    }

    /// <summary>True for Ctrl / Alt / Win combinations, which other apps are likely to use as shortcuts.</summary>
    public static bool IsShortcut(string? spec) =>
        TryParse(spec, out uint modifiers, out _) && (modifiers & (MOD_CONTROL | MOD_ALT | MOD_WIN)) != 0;

    public static string Format(uint modifiers, Keys key)
    {
        var parts = new List<string>();
        if ((modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & MOD_WIN) != 0) parts.Add("Win");
        string name = key.ToString();
        if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) name = name[1..];
        parts.Add(name);
        return string.Join("+", parts);
    }

    /// <summary>The modifiers physically held right now (safe to call from a low-level hook).</summary>
    public static uint HeldModifiers()
    {
        uint mods = 0;
        if (GetAsyncKeyState(VK_CONTROL) < 0) mods |= MOD_CONTROL;
        if (GetAsyncKeyState(VK_MENU) < 0) mods |= MOD_ALT;
        if (GetAsyncKeyState(VK_SHIFT) < 0) mods |= MOD_SHIFT;
        if (GetAsyncKeyState(VK_LWIN) < 0 || GetAsyncKeyState(VK_RWIN) < 0) mods |= MOD_WIN;
        return mods;
    }

    public static bool IsModifierKey(int vk) =>
        vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN or (>= 0xA0 and <= 0xA5);

    public static bool IsVolumeKey(int vk) => vk is VK_VOLUME_UP or VK_VOLUME_DOWN or VK_VOLUME_MUTE;
}
