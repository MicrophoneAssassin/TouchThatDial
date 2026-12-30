using System.Diagnostics;

namespace TouchThatDial;

// The tray menu and its items.
internal sealed partial class TrayApplicationContext
{
    /// <summary>Gives a submenu the main menu's font and rounded corners.</summary>
    private void StyleSubmenu(ToolStripMenuItem item)
    {
        var dropDown = item.DropDown;
        dropDown.HandleCreated += (_, _) => Ui.RoundCorners(dropDown.Handle);
        item.DropDownOpening += (_, _) =>
        {
            dropDown.Font = _menu.Font;
            if (dropDown.IsHandleCreated) Ui.RoundCorners(dropDown.Handle);
        };
    }

    /// <summary>A greyed-out menu line that only shows information.</summary>
    private static ToolStripMenuItem InfoItem(string text) => new(text) { Enabled = false };

    private static void ClearMenu(ToolStripMenuItem menu)
    {
        foreach (var old in menu.DropDownItems.Cast<ToolStripItem>().ToList()) old.Dispose();
        menu.DropDownItems.Clear();
    }

    // ---- Menu ---------------------------------------------------------------------

    private void OnMenuOpening()
    {
        SafePoll();
        UpdateIndicators();
        ShowChecked(_startupItem, StartupRegistration.IsEnabled, "startup entry");
        ShowChecked(_startMenuItem, StartMenuShortcut.Exists, "Start menu shortcut");
        ShowChecked(_desktopItem, StartMenuShortcut.DesktopExists, "desktop shortcut");
        RebuildGameSourceMenu();
        RebuildButtonsMenu();
    }

    private static void ShowChecked(ToolStripMenuItem item, Func<bool> isEnabled, string what)
    {
        try { item.Checked = isEnabled(); }
        catch (Exception ex) { Log.Write($"Reading {what} failed", ex); }
    }

    private void RebuildGameSourceMenu()
    {
        ClearMenu(_gameSourceItem);
        var items = _gameSourceItem.DropDownItems;

        string? selected = _config.GameProcess;
        items.Add(new ToolStripMenuItem("All Other Apps (Auto)", null, (_, _) => SetGameSource(null)) { Checked = selected is null });
        items.Add(new ToolStripSeparator());

        var running = _mixer.GetGameSourceCandidates().ToList();
        var names = running.ToList();
        if (selected is not null && !ProcessNames.Contains(running, selected)) names.Insert(0, selected);
        if (names.Count == 0) items.Add(InfoItem("(no other apps playing audio)"));

        foreach (string name in names)
        {
            string text = ProcessNames.Contains(running, name) ? name : $"{name} (not running)";
            items.Add(new ToolStripMenuItem(text, null, (_, _) => SetGameSource(name))
            {
                Checked = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase),
            });
        }
    }

    private void SetGameSource(string? processName)
    {
        UpdateConfigOnDisk(config => config.GameProcess = processName);
        ShowBalanceHud(force: false);
    }

    private void ToggleStartup() => Toggle(_startupItem, StartupRegistration.IsEnabled, StartupRegistration.SetEnabled,
        "startup entry", "startup setting");

    private void ToggleStartMenu() => Toggle(_startMenuItem, StartMenuShortcut.Exists, StartMenuShortcut.SetEnabled,
        "Start menu shortcut", "Start menu shortcut");

    private void ToggleDesktopShortcut() => Toggle(_desktopItem, StartMenuShortcut.DesktopExists, StartMenuShortcut.SetDesktopEnabled,
        "desktop shortcut", "desktop shortcut");

    /// <summary>Flips a Windows integration on or off, reporting a failure to the log and the user.</summary>
    private void Toggle(ToolStripMenuItem item, Func<bool> isEnabled, Action<bool> setEnabled, string logName, string userName)
    {
        try
        {
            bool enable = !isEnabled();
            setEnabled(enable);
            item.Checked = enable;
        }
        catch (Exception ex)
        {
            Log.Write($"Changing {logName} failed", ex);
            Notify($"Could not change the {userName}: {ex.Message}", ToolTipIcon.Error);
        }
    }

    private void OpenLog()
    {
        string path = Path.Combine(ConfigStore.Folder, "log.txt");
        if (!File.Exists(path)) Log.Write("Log opened");
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Write("Opening the log failed", ex);
            Notify($"Could not open the log: {ex.Message}", ToolTipIcon.Error);
        }
    }
}
