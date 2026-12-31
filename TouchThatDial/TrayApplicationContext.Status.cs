namespace TouchThatDial;

// What the tray icon, tooltip and status line show, and notifications.
internal sealed partial class TrayApplicationContext
{
    // ---- Status ---------------------------------------------------------------------

    private void UpdateIndicators()
    {
        var mode = _hook.EffectiveMode;
        if (mode == DialMode.Mic && _micLevel < 0) _micLevel = _mixer.GetMicLevel();

        string balance = ChatMix.Describe(_mixer.Balance);
        string mic = _micLevel >= 0 ? $"{_micLevel}%" : "n/a";
        string output = mode == DialMode.Output ? OutputSwitcher.CurrentName() ?? "none" : "";

        _statusItem.Text = _bypassed ? $"Balance: {balance} — PAUSED" : mode switch
        {
            DialMode.Media => "Media Scrub mode",
            DialMode.App => "App Volume mode",
            DialMode.GrooveBox => "GrooveBox mode",
            DialMode.Statsquatch => "Statsquatch mode",
            DialMode.Output => $"Output: {output.Replace("&", "&&")} — Audio Output mode",
            DialMode.Mic => $"Mic volume: {mic} — Mic Volume mode",
            DialMode.Master => $"Balance: {balance} — Master Volume mode",
            _ => $"Balance: {balance}",
        };
        _bypassItem.Checked = _bypassed;
        _resetItem.Enabled = !_bypassed;
        foreach (var (itemMode, item) in _modeItems) item.Checked = _hook.Mode == itemMode;

        var (gameCount, chatCount) = mode == DialMode.ChatMix ? _mixer.BucketCounts() : default;
        string tip = _bypassed ? $"Touch That Dial — paused\n{balance}" : mode switch
        {
            DialMode.Media => "Touch That Dial — Media Scrub mode",
            DialMode.App => "Touch That Dial — App Volume mode",
            DialMode.GrooveBox => "Touch That Dial — GrooveBox mode",
            DialMode.Statsquatch => "Touch That Dial — Statsquatch mode",
            DialMode.Output => $"Touch That Dial — Audio Output mode\n{output}",
            DialMode.Mic => $"Touch That Dial — Mic Volume mode\n{mic}",
            DialMode.Master => $"Touch That Dial — Master Volume mode\n{balance}",
            _ => $"Touch That Dial\n{balance}\nGame: {_config.GameProcess ?? "Auto"} ({gameCount}) · Chat: {chatCount}",
        };
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;

        int micLevel = mode == DialMode.Mic ? _micLevel : -1;
        int volumeLevel = mode == DialMode.Master ? _mixer.GetMasterLevel() : mode == DialMode.App ? _appLevel : -1;
        // Everything the icon shows. Handing the taskbar a new one is only worth it when something changed.
        var look = (mode, _bypassed, _mixer.Balance, micLevel, volumeLevel, HudOverlay.TrayGame, HudOverlay.TrayChat, SystemInformation.SmallIconSize.Width);
        if (_icon is not null && look == _iconLook) return;
        _iconLook = look;

        var old = _icon;
        _icon = TrayIconRenderer.Create(_mixer.Balance, _bypassed,
            masterMode: mode == DialMode.Master,
            micLevel: micLevel,
            mediaMode: mode == DialMode.Media,
            appMode: mode == DialMode.App,
            volumeLevel: volumeLevel,
            outputMode: mode == DialMode.Output,
            grooveMode: mode == DialMode.GrooveBox,
            stripMode: mode == DialMode.Statsquatch);
        _tray.Icon = _icon;
        old?.Dispose();
    }

    private (DialMode, bool, int, int, int, Color, Color, int) _iconLook;

    private int _masterRedrawQueued; // 1 while a redraw is posted, so a burst of notifications draws once

    /// <summary>
    /// Master volume moved (COM thread). In pass-through mode Windows handles the dial's keys itself,
    /// so this is the only way the tray pointer learns the new level.
    /// </summary>
    private void OnMasterVolumeChanged()
    {
        if (Interlocked.Exchange(ref _masterRedrawQueued, 1) == 1) return;
        _ui.Post(_ =>
        {
            Interlocked.Exchange(ref _masterRedrawQueued, 0);
            if (_shutDown || _hook.EffectiveMode != DialMode.Master) return;
            UpdateIndicators();
        }, null);
    }

    private void Notify(string text, ToolTipIcon icon) => _tray.ShowBalloonTip(4000, "Touch That Dial", text, icon);
}
