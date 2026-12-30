using Microsoft.Win32;

namespace TouchThatDial;

// Polling, system events and shutdown.
internal sealed partial class TrayApplicationContext
{
    private int _savedBalance; // what state.json holds

    /// <summary>Saves the balance soon after a change, not only on exit, so it survives a crash. Never while the dial is turning.</summary>
    private void SaveBalanceIfChanged()
    {
        if (_shutDown || _state.Balance == _savedBalance || Environment.TickCount64 - _hook.LastUsed < 2000) return;
        _savedBalance = _state.Balance; // even if it fails: exiting tries again
        ConfigStore.SaveState(_state);
    }

    private void SafePoll()
    {
        if (_shutDown) return;
        try
        {
            _mixer.Poll();
        }
        catch (Exception ex)
        {
            Log.Write("Session refresh failed", ex);
        }
    }

    private void OnForegroundChanged()
    {
        if (_shutDown) return;
        try { _mixer.FollowForeground(); }
        catch (Exception ex) { Log.Write("Adjusting Discord's sounds failed", ex); }
    }

    // ---- System events ------------------------------------------------------------------

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        _ui.Post(_ =>
        {
            if (_shutDown) return;
            try
            {
                _hook.Reinstall(); // Windows can drop low-level hooks across sleep
            }
            catch (Exception ex)
            {
                Log.Write("Re-installing the keyboard hook failed", ex);
            }
            _mixer.CheckDevices();
            SafePoll();
            UpdateIndicators(); // re-installing let go of any held button
        }, null);
    }

    // Ended, not Ending: a shutdown can still be cancelled while it is only ending, which would leave a dead app running.
    private void OnSessionEnded(object? sender, SessionEndedEventArgs e) => _ui.Send(_ => Shutdown(), null);

    // ---- Shutdown -----------------------------------------------------------------------

    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnded -= OnSessionEnded;
        _pollTimer.Stop();
        _learnTimeout.Stop();
        _outputTimer.Stop();
        _passedTimer.Stop();

        // Each step on its own, so one failing can't leave the apps turned down or the tray icon behind.
        ConfigStore.SaveState(_state);
        Try("Closing the windows", () =>
        {
            _devicePage?.BoundDialog?.Close();
            _settingsForm?.Close();
        });
        Try("Removing the foreground watch", _foreground.Dispose);
        Try("Removing the keyboard hook", _hook.Dispose);
        Try("Removing the hotkey", _hotKey.Dispose);
        if (_config.RestoreVolumesOnExit) Try("Restoring volumes", _mixer.RestoreTouched);
        Try("Closing the audio devices", _mixer.Dispose);

        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        _hud.Dispose();
        _pollTimer.Dispose();
        _learnTimeout.Dispose();
        _pickerTimeout.Dispose();
        _outputTimer.Dispose();
        _passedTimer.Dispose();
        _icon?.Dispose();
    }

    private static void Try(string what, Action step)
    {
        try { step(); }
        catch (Exception ex) { Log.Write($"{what} failed", ex); }
    }

    protected override void ExitThreadCore()
    {
        Shutdown();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Shutdown();
        base.Dispose(disposing);
    }
}
