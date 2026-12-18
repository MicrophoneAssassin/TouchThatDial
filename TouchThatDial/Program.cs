namespace TouchThatDial;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, @"Local\TouchThatDial.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance) return; // already running in the tray

        ApplicationConfiguration.Initialize();
        // Must be set before any control (including the sync context's marshaling control) is created.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        // The keyboard hook posts work back to this thread, so make sure the WinForms context exists up front.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        Application.ThreadException += (_, e) => Log.Write("Unhandled UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Fatal exception", e.ExceptionObject as Exception);

        try
        {
            Application.Run(new TrayApplicationContext());
        }
        catch (Exception ex)
        {
            Log.Write("Startup failed", ex);
            MessageBox.Show($"Touch That Dial could not start:\n\n{ex.Message}", "Touch That Dial",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
