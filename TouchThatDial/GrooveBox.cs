namespace TouchThatDial;

/// <summary>
/// Works the low-pass filter in Four on the Floor, a separate groovebox app. It reads "+" (open) and "-" (close) as
/// typed characters and moves the filter 5% for each.
/// </summary>
internal static class GrooveBox
{
    // The installed app, and the one built from its source.
    private static readonly string[] AppNames = { "FourOnTheFloor", "FourOnTheFloor.App" };

    /// <summary>One detent. Types nothing and returns false unless Four on the Floor is the foreground window.</summary>
    public static bool TurnFilter(bool open)
    {
        if (!ProcessNames.Contains(AppNames, MediaScrub.ForegroundProcessName())) return false;
        MediaScrub.SendChar(open ? '+' : '-');
        return true;
    }
}
