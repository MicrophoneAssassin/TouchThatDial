namespace TouchThatDial;

/// <summary>A "Touch That Dial" shortcut in the per-user Start menu, so the app can be found and launched from the Windows button.</summary>
internal static class StartMenuShortcut
{
    private static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    private static string LinkPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Touch That Dial.lnk");

    public static bool Exists() => File.Exists(LinkPath);

    public static void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            if (File.Exists(LinkPath)) File.Delete(LinkPath);
            return;
        }

        Type shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic link = shell.CreateShortcut(LinkPath);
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
            if (Exists()) SetEnabled(true);
        }
        catch (Exception ex)
        {
            Log.Write("Could not refresh the Start menu shortcut", ex);
        }
    }
}
