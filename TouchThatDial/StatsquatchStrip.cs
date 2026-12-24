using System.Runtime.InteropServices;

namespace TouchThatDial;

/// <summary>
/// Turns the second panel of the strip that Statsquatch, a separate app, shows along the bottom of a screen. The
/// strip's window takes a registered message: wParam 1 is the next screen, -1 the previous one, and it answers 1 if
/// it had a panel to turn. The window's title and the message's name are set in Statsquatch's sender/Strip.cs.
/// </summary>
internal static class StatsquatchStrip
{
    private const uint SMTO_ABORTIFHUNG = 2;
    private static readonly uint DialMessage = RegisterWindowMessage("Statsquatch.Dial");

    /// <summary>One detent. False if the strip is closed, hidden, or too narrow for a second panel.</summary>
    public static bool Turn(bool forward)
    {
        IntPtr strip = FindWindow(null, "Statsquatch strip");
        return strip != IntPtr.Zero
               && SendMessageTimeout(strip, DialMessage, forward ? 1 : -1, 0, SMTO_ABORTIFHUNG, 200, out IntPtr answer) != IntPtr.Zero
               && answer != IntPtr.Zero;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags,
        uint timeoutMs, out IntPtr answer);
}
