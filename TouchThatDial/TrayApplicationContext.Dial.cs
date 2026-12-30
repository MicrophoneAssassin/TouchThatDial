namespace TouchThatDial;

// What a turn of the dial does in each mode, and the ChatMix balance.
internal sealed partial class TrayApplicationContext
{
    private readonly System.Windows.Forms.Timer _passedTimer = new() { Interval = 250 }; // time Windows gets to act on the dial
    private int _passedDetents; // turns left to Windows since the timer started, up minus down
    private long _passedSince;
    private bool _passedLogged;
    private double _exactBalance; // balance with the fraction kept, for steps like 100 / 30 detents
    private int _micLevel = -1;
    private int _appLevel = -1; // last level the dial set in App Volume mode; -1 = unknown

    // ---- Dial -------------------------------------------------------------------

    private void OnDialAction(DialAction action)
    {
        if (_shutDown || _bypassed) return;
        int step = _config.MasterVolumeStep;
        switch (action)
        {
            case DialAction.TowardGame: TurnBalance(-1); break;
            case DialAction.TowardChat: TurnBalance(1); break;
            case DialAction.Reset: SetBalance(0); break;
            case DialAction.MasterUp: TurnMaster(step); break;
            case DialAction.MasterDown: TurnMaster(-step); break;
            case DialAction.MasterPassedUp: PassedTurn(1); break;
            case DialAction.MasterPassedDown: PassedTurn(-1); break;
            case DialAction.MicUp: TurnMic(step); break;
            case DialAction.MicDown: TurnMic(-step); break;
            case DialAction.MediaForward: TurnScrub(forward: true); break;
            case DialAction.MediaBack: TurnScrub(forward: false); break;
            case DialAction.AppUp: TurnApp(step); break;
            case DialAction.AppDown: TurnApp(-step); break;
            case DialAction.SpotifyUp: TurnMediaApps(step); break;
            case DialAction.SpotifyDown: TurnMediaApps(-step); break;
            case DialAction.OutputNext: StepOutput(1); break;
            case DialAction.OutputPrevious: StepOutput(-1); break;
            case DialAction.GrooveUp: TurnPad(up: true); break;
            case DialAction.GrooveDown: TurnPad(up: false); break;
            case DialAction.PatternNext: ChangePattern(next: true); break;
            case DialAction.PatternPrevious: ChangePattern(next: false); break;
            case DialAction.GrooveSwitchAxis: SwitchGrooveAxis(); break;
            case DialAction.PanelNext: TurnPanel(forward: true); break;
            case DialAction.PanelPrevious: TurnPanel(forward: false); break;
        }
    }

    /// <summary>One detent of ChatMix: +1 toward Chat, -1 toward Game (the other way around with InvertDirection).</summary>
    private void TurnBalance(int direction)
    {
        if (_config.InvertDirection) direction = -direction;
        // Keep the fraction between detents, unless the balance was changed some other way.
        if (RoundBalance(_exactBalance) != _mixer.Balance) _exactBalance = _mixer.Balance;
        _exactBalance = Math.Clamp(_exactBalance + direction * _config.StepSize, ChatMix.Min, ChatMix.Max);
        SetBalance(RoundBalance(_exactBalance));
    }

    private void TurnMaster(int delta)
    {
        int level = _mixer.AdjustMaster(delta);
        UpdateIndicators();
        if (level >= 0 && _config.ShowHud) _hud.ShowLevel("MASTER", null, level, MasterAccent);
    }

    /// <summary>A turn went to Windows. Gives it a moment, then <see cref="CheckPassedTurns"/> looks whether it did anything.</summary>
    private void PassedTurn(int direction)
    {
        if (!_passedTimer.Enabled)
        {
            _passedDetents = 0;
            _passedSince = _hook.LastUsed;
            _passedTimer.Start();
        }
        _passedDetents += direction;
    }

    /// <summary>
    /// Changes the master volume here if Windows ignored the volume keys. It hands them to the window in front and the
    /// desktop shell, and right after signing in neither may be there to act on them. Some apps also keep the keys for
    /// themselves. Without the HUD: PassThrough means Windows' own volume display, not this app's.
    /// </summary>
    private void CheckPassedTurns()
    {
        _passedTimer.Stop();
        if (_shutDown || _passedDetents == 0 || !_mixer.WatchingMaster || _mixer.LastMasterChange >= _passedSince) return;
        // Nothing changes at the end of the range either.
        int level = _mixer.GetMasterLevel();
        if (level < 0 || (_passedDetents > 0 ? level >= 100 : level <= 0)) return;
        if (!_passedLogged) Log.Write($"Windows didn't act on the volume keys (in front: '{MediaScrub.ForegroundProcessName()}'); changing the volume directly");
        _passedLogged = true;
        _mixer.AdjustMaster(_passedDetents * _config.MasterVolumeStep);
        UpdateIndicators();
    }

    private void TurnMic(int delta)
    {
        _micLevel = _mixer.AdjustMic(delta);
        UpdateIndicators();
        if (_micLevel < 0) _hud.ShowMessage("MIC VOLUME", "No microphone found", AlertAccent);
        else if (_config.ShowHud) _hud.ShowLevel("MIC", null, _micLevel, MicAccent);
    }

    private void TurnScrub(bool forward)
    {
        var result = MediaScrub.Seek(forward != _config.InvertDirection);
        if (_config.ShowHud) _hud.ShowScrub(result, MediaAccent);
    }

    private void TurnApp(int delta)
    {
        AppVolumeResult? result = null;
        try { result = _mixer.AdjustForegroundApp(delta); }
        catch (Exception ex) { Log.Write("App volume change failed", ex); }
        _appLevel = result?.Level ?? -1;
        UpdateIndicators();

        if (!_config.ShowHud) return;
        if (result is not { } app) _hud.ShowMessage("APP VOLUME", "No foreground app", AlertAccent);
        else if (app.Level < 0) _hud.ShowMessage("APP VOLUME", $"{app.App} isn't playing audio", AlertAccent);
        else _hud.ShowLevel("APP VOLUME", app.App, app.Level, AppAccent);
    }

    private void TurnPad(bool up)
    {
        bool sent = GrooveBox.TurnPad(up);
        if (!_config.ShowHud) return;
        if (sent && GrooveBox.OnSquelch) _hud.ShowNudge("SQUELCH", up ? "MORE" : "LESS", up, GrooveAccent);
        else if (sent) _hud.ShowNudge("FILTER", up ? "OPEN" : "CLOSE", up, GrooveAccent);
        else ShowGrooveNotInFront();
    }

    private void ChangePattern(bool next)
    {
        bool sent = GrooveBox.ChangePattern(next);
        if (!_config.ShowHud) return;
        if (sent) _hud.ShowNudge("PATTERN", next ? "NEXT" : "BACK", next, GrooveAccent);
        else ShowGrooveNotInFront();
    }

    private void SwitchGrooveAxis()
    {
        bool switched = GrooveBox.SwitchAxis();
        if (!_config.ShowHud) return;
        if (switched) _hud.ShowMessage("GROOVEBOX", GrooveBox.OnSquelch ? "Dial works the squelch" : "Dial works the filter", GrooveAccent);
        else ShowGrooveNotInFront();
    }

    private void ShowGrooveNotInFront() =>
        _hud.ShowMessage("GROOVEBOX", "Four on the Floor isn't in front", AlertAccent);

    private void TurnPanel(bool forward)
    {
        bool turned = StatsquatchStrip.Turn(forward);
        if (!_config.ShowHud) return;
        if (turned) _hud.ShowNudge("PANEL", forward ? "NEXT" : "BACK", forward, AppAccent);
        else _hud.ShowMessage("STATSQUATCH", "The strip isn't showing a second panel", AlertAccent);
    }

    /// <summary>Spotify and browsers (YouTube), while a ToggleSpotify button has them switched on.</summary>
    private void TurnMediaApps(int delta)
    {
        IReadOnlyList<AppVolumeResult> apps = Array.Empty<AppVolumeResult>();
        try { apps = _mixer.AdjustMediaApps(delta); }
        catch (Exception ex) { Log.Write("Spotify / YouTube volume change failed", ex); }

        if (!_config.ShowHud) return;
        if (apps.Count == 0) _hud.ShowMessage("SPOTIFY / YOUTUBE", "Nothing is playing audio", AlertAccent);
        else if (apps.Count == 1) _hud.ShowLevel("MEDIA", apps[0].App, apps[0].Level, AppAccent);
        else _hud.ShowMessage("SPOTIFY / YOUTUBE", string.Join("  ·  ", apps.Select(a => $"{a.App} {a.Level}%")), AppAccent);
    }

    private static int RoundBalance(double balance) => (int)Math.Round(balance, MidpointRounding.AwayFromZero);

    private void SetBalance(int balance)
    {
        try
        {
            _mixer.SetBalance(balance);
        }
        catch (Exception ex)
        {
            Log.Write("Applying balance failed", ex);
        }
        _state.Balance = _mixer.Balance;
        UpdateIndicators();
        ShowBalanceHud(force: false);
    }

    private void ShowBalanceHud(bool force)
    {
        if (_config.ShowHud || force) _hud.ShowBalance(_mixer.Balance);
    }
}
