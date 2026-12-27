namespace TouchThatDial;

/// <summary>A "Touch That Dial" shortcut in the per-user Start menu, so the app can be found and launched from the Windows button.</summary>
internal static class StartMenuShortcut
{
    private static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    private static string LinkPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Touch That Dial.lnk");

    public static bool Exists() => File.Exists(LinkPath);

    private static string DesktopLinkPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Touch That Dial.lnk");

    public static bool DesktopExists() => File.Exists(DesktopLinkPath);

    public static void SetDesktopEnabled(bool enabled)
    {
        if (!enabled)
        {
            if (File.Exists(DesktopLinkPath)) File.Delete(DesktopLinkPath);
            return;
        }
        Create(DesktopLinkPath);
    }

    /// <summary>Adds the Start menu shortcut once, so a fresh or existing install can be found from Start.
    /// A marker file remembers it was done, so removing the shortcut later sticks.</summary>
    public static void EnsureOnce()
    {
        string marker = Path.Combine(ConfigStore.Folder, "startmenu-offered");
        if (File.Exists(marker)) return;
        try
        {
            if (!Exists()) SetEnabled(true);
            File.WriteAllText(marker, "The Start menu shortcut was added automatically once. Delete it from the tray menu to remove it for good.");
        }
        catch (Exception ex)
        {
            Log.Write("Could not add the Start menu shortcut", ex);
        }
    }

    public static void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            if (File.Exists(LinkPath)) File.Delete(LinkPath);
            return;
        }

        Create(LinkPath);
    }

    /// <param name="onlyIfMoved">Leave a shortcut that already points at this exe alone.</param>
    private static void Create(string linkPath, bool onlyIfMoved = false)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(linkPath);
        if (onlyIfMoved && string.Equals((string)link.TargetPath, ExePath, StringComparison.OrdinalIgnoreCase)) return;
        link.TargetPath = ExePath;
        link.WorkingDirectory = Path.GetDirectoryName(ExePath) ?? "";
        link.Description = "Touch That Dial - ChatMix for any volume knob";
        link.IconLocation = ExePath + ",0";
        link.Save();
    }

    /// <summary>If the exe was moved, point an existing shortcut at the new location.</summary>
    public static void RefreshPathIfEnabled()
    {
        try
        {
            if (Exists()) Create(LinkPath, onlyIfMoved: true);
            if (DesktopExists()) Create(DesktopLinkPath, onlyIfMoved: true);
        }
        catch (Exception ex)
        {
            Log.Write("Could not refresh the Start menu shortcut", ex);
        }
    }
}
