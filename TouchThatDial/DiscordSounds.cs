using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TouchThatDial;

/// <summary>
/// Tells Discord's own sounds apart from its voice chat. Discord plays message sounds through a helper process
/// (Chromium's audio service) and voice from another one, so Windows gives each its own volume.
/// </summary>
internal static class DiscordSounds
{
    private static readonly string[] Names = { "Discord", "DiscordPTB", "DiscordCanary" };

    public static bool IsDiscord(string processName) => ProcessNames.Contains(Names, processName);

    /// <summary>Whether Discord is running, in a window or just in the tray.</summary>
    public static bool IsRunning()
    {
        bool running = false;
        foreach (string name in Names)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                running = true;
                process.Dispose();
            }
        }
        return running;
    }

    /// <summary>True for the process that plays message sounds. False when in doubt, so voice is never turned down.</summary>
    public static bool IsSoundProcess(string processName, int pid) =>
        IsDiscord(processName) && CommandLine(pid).Contains("audio.mojom.AudioService", StringComparison.Ordinal);

    private static string CommandLine(int pid)
    {
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (process == IntPtr.Zero) return "";
        IntPtr buffer = IntPtr.Zero;
        try
        {
            // A UNICODE_STRING followed by its text; at most 64 KB of text.
            const int size = 0x10000 + 64;
            buffer = Marshal.AllocHGlobal(size);
            if (NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, size, out _) != 0) return "";
            var text = Marshal.PtrToStructure<UNICODE_STRING>(buffer);
            return text.Buffer == IntPtr.Zero ? "" : Marshal.PtrToStringUni(text.Buffer, text.Length / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(process);
        }
    }

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ProcessCommandLineInformation = 60;

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length; // in bytes
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int size, out int returned);
}
