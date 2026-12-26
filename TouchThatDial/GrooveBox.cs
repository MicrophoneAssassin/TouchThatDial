namespace TouchThatDial;

/// <summary>
/// Works the squelch pad in Four on the Floor, a separate groovebox app, one axis at a time. It reads "+" and "-"
/// (filter, across the pad) and "'" and ";" (squelch, up the pad) as typed characters and moves 5% for each. The
/// knob press and the dial's top middle button switch the axis; the outer top buttons change its pattern ("," and ".").
/// </summary>
internal static class GrooveBox
{
    // The installed app, and the one built from its source.
    private static readonly string[] AppNames = { "FourOnTheFloor", "FourOnTheFloor.App" };

    public static bool InFront => ProcessNames.Contains(AppNames, MediaScrub.ForegroundProcessName());

    /// <summary>Whether the dial moves the pad's squelch axis. Otherwise it moves the filter.</summary>
    public static bool OnSquelch { get; private set; }

    /// <summary>One detent on the current axis. Types nothing and returns false unless Four on the Floor is the foreground window.</summary>
    public static bool TurnPad(bool up)
    {
        if (!InFront) return false;
        MediaScrub.SendChar(OnSquelch ? (up ? '\'' : ';') : (up ? '+' : '-'));
        return true;
    }

    /// <summary>Switches the dial to the pad's other axis. Like <see cref="TurnPad"/>, only while the app is in front.</summary>
    public static bool SwitchAxis()
    {
        if (!InFront) return false;
        OnSquelch = !OnSquelch;
        return true;
    }

    /// <summary>Goes to the next or previous of the genre's patterns, only while the app is in front.</summary>
    public static bool ChangePattern(bool next)
    {
        if (!InFront) return false;
        MediaScrub.SendChar(next ? '.' : ',');
        return true;
    }
}
