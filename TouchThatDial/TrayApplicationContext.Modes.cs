namespace TouchThatDial;

// Which mode the dial is in: buttons, knob press, pause, the default mode and mode announcements.
internal sealed partial class TrayApplicationContext
{
    private bool _scrubPaused; // in Master Volume by a knob press in Media Scrub; the next press goes back
    private DialMode _defaultMode; // follows Discord, see FollowDiscord

    // ---- Modes ----------------------------------------------------------------------

    private void OnButtonPressed(ButtonAction action)
    {
        if (_shutDown) return;
        switch (action)
        {
            case ButtonAction.CycleMode:
            case ButtonAction.ToggleMode:
                CycleToNextMode();
                break;
            case ButtonAction.ChatMixMode:
                SetMode(DialMode.ChatMix, announce: true);
                break;
            case ButtonAction.MasterMode:
                SetMode(DialMode.Master, announce: true);
                break;
            case ButtonAction.TogglePause:
                ToggleBypass();
                break;
            case ButtonAction.ResetBalance:
                if (!_bypassed) SetBalance(0);
                break;
        }
    }

    private void OnSpotifyHoldChanged(bool held)
    {
        if (_shutDown) return;
        // The button overrides whatever menu is up: drop the mode picker, and settle a waiting output switch now
        // so its list doesn't come back over the volume.
        bool pickerWasOpen = _pickerActive;
        CancelPicker();
        ApplyOutput(announce: false);

        if (!_config.ShowHud && !pickerWasOpen) return;
        if (held) _hud.ShowMessage("SPOTIFY / YOUTUBE ON", "Dial controls Spotify + YouTube  ·  click again to go back", AppAccent);
        else _hud.ShowMessage("SPOTIFY / YOUTUBE OFF", "Dial back to normal", AppAccent);
    }

    private void OnHoldChanged(bool held)
    {
        if (_shutDown) return;
        UpdateIndicators();
        if (held) AnnounceMode(DialMode.Master, holding: true);
        else if (_hook.Mode == DialMode.ChatMix) ShowBalanceHud(force: false);
    }

    private IReadOnlyList<DialMode> CycleOrder => DialModes.Resolve(_config.CycleModes);

    /// <summary>
    /// The knob press cycles modes, except in Media Scrub: there it goes to Master Volume and back, to change the volume
    /// of what is playing.
    /// </summary>
    private void OnKnobPressed()
    {
        if (_shutDown) return;
        if (_scrubPaused)
        {
            SetMode(DialMode.Media, announce: true);
        }
        else if (_hook.Mode == DialMode.Media && ModeButtonAssigned)
        {
            SetMode(DialMode.Master, announce: false);
            _scrubPaused = true;
            if (_config.ShowHud) _hud.ShowMessage("MASTER VOLUME", "Press the dial again to go back to Media Scrub", MasterAccent);
        }
        else
        {
            CycleToNextMode();
        }
    }

    /// <summary>A button can choose any mode. Without one, the knob press has to keep cycling or it couldn't leave Media Scrub.</summary>
    private bool ModeButtonAssigned =>
        _config.ButtonBindings.Select(b => b.Action).Concat(_config.ChordBindings.Select(c => c.Action))
            .Any(a => a is ButtonAction.ModePicker or ButtonAction.CycleMode or ButtonAction.ToggleMode);

    private void CycleToNextMode()
    {
        var order = CycleOrder;
        // Not in the cycle (-1, e.g. picked from the menu) → start at the first mode in the cycle.
        int index = order.ToList().IndexOf(_hook.Mode);
        SetMode(order[(index + 1) % order.Count], announce: true);
    }

    private void SetMode(DialMode mode, bool announce)
    {
        if (mode == DialMode.App) _appLevel = -1; // a different app may be in front by now
        ApplyOutput(announce: false); // leaving Audio Output mode keeps the highlighted device
        if (mode == DialMode.Output && _hook.Mode != DialMode.Output) _beforeOutput = _hook.Mode;
        _hook.Touch(); // so a mode just chosen gets the full idle time
        _hook.SpotifyOff(); // choosing a mode takes the dial back from Spotify / YouTube
        _hook.Mode = mode;
        _scrubPaused = false;
        ClaimMediaKeys();
        UpdateIndicators();
        if (announce) AnnounceMode(mode, holding: false);
    }

    /// <summary>GrooveBox mode with the groovebox in front: get the media keys before a music player does.</summary>
    private void ClaimMediaKeys()
    {
        if (!_shutDown && _hook.Mode == DialMode.GrooveBox && GrooveBox.InFront) _hook.MoveToFront();
    }

    /// <summary>ChatMix while in a Discord voice chat, else Master Volume: with nobody to talk to there is nothing to mix.</summary>
    private DialMode CurrentDefaultMode() => _mixer.DiscordInVoice() ? DialMode.ChatMix : DialMode.Master;

    private bool _voiceChatGone; // the last poll didn't find the Discord voice chat there was before

    /// <summary>
    /// Joined or left a Discord voice chat: moves the dial to the new default mode, unless it is in a mode someone chose instead.
    /// Silently, for the same reason as <see cref="ReturnToDefaultIfIdle"/>.
    /// </summary>
    private void FollowDiscord()
    {
        if (_shutDown) return;
        DialMode mode;
        try { mode = CurrentDefaultMode(); }
        catch (Exception ex) { Log.Write("Looking for a Discord voice chat failed", ex); return; }
        // Discord stops recording for a moment when the microphone changes, so only a second look in a row counts as leaving.
        bool gone = mode != _defaultMode && mode == DialMode.Master;
        bool firstLook = gone && !_voiceChatGone;
        _voiceChatGone = gone;
        if (mode == _defaultMode || firstLook) return;
        if (_hook.Mode == _defaultMode && !_scrubPaused)
        {
            if (DialBusy || _hook.SpotifyOn) return; // tried again on the next poll
            SetMode(mode, announce: false);
        }
        if (_beforeOutput == _defaultMode) _beforeOutput = mode;
        _defaultMode = mode;
        Log.Write($"Discord voice chat {(mode == DialMode.ChatMix ? "joined" : "left")}: default mode is now {mode}, dial is in {_hook.Mode}");
    }

    /// <summary>Something is still waiting on the dial, so its mode shouldn't change by itself.</summary>
    private bool DialBusy => _pickerActive || _outputs is not null || _hook.HoldingMaster || _hook.IsLearning || _hook.Measuring;

    /// <summary>
    /// Puts an abandoned dial back on the default mode. Silently: nobody is using it, and a HUD would pop up over
    /// whatever is on screen. The tray icon shows the change. Media Scrub stays: watching something leaves the dial alone
    /// for long stretches.
    /// </summary>
    private void ReturnToDefaultIfIdle()
    {
        int seconds = _config.MasterAfterIdleSeconds;
        if (_shutDown || _bypassed || seconds == 0) return;
        // Playing the groovebox with the mouse, keys or pads isn't leaving the dial. The idle time starts once another
        // window is in front.
        if (_hook.Mode == DialMode.GrooveBox && GrooveBox.InFront) _hook.Touch();
        if (Environment.TickCount64 - _hook.LastUsed < seconds * 1000L) return;
        if ((_hook.Mode == _defaultMode && !_hook.SpotifyOn && !_scrubPaused) || DialBusy) return;
        if (_hook.Mode == DialMode.Media || _scrubPaused)
        {
            if (!_hook.SpotifyOn) return;
            _hook.SpotifyOff();
            UpdateIndicators();
            Log.Write($"Dial idle for {seconds}s: Spotify / YouTube off, staying in {_hook.Mode}");
            return;
        }
        SetMode(_defaultMode, announce: false);
        Log.Write($"Dial idle for {seconds}s: back to {_defaultMode}");
    }

    private void AnnounceMode(DialMode mode, bool holding)
    {
        if (!_config.ShowHud) return;
        string position = CyclePosition(mode);
        switch (mode)
        {
            case DialMode.ChatMix:
                ShowBalanceHud(force: false);
                break;
            case DialMode.Media:
                _hud.ShowMessage("MEDIA SCRUB MODE", $"Dial seeks the foreground player{position}", MediaAccent);
                break;
            case DialMode.App:
                _hud.ShowMessage("APP VOLUME MODE", $"Dial controls the foreground app's volume{position}", AppAccent);
                break;
            case DialMode.GrooveBox:
                _hud.ShowMessage("GROOVEBOX MODE", $"Dial works the groovebox {(GrooveBox.OnSquelch ? "squelch" : "filter")}{position}", GrooveAccent);
                break;
            case DialMode.Statsquatch:
                _hud.ShowMessage("STATSQUATCH MODE", $"Dial changes the strip's second panel{position}", AppAccent);
                break;
            case DialMode.Output:
                IReadOnlyList<OutputDevice> outputs = Array.Empty<OutputDevice>();
                int current = -1;
                try { (outputs, current) = OutputSwitcher.List(); }
                catch (Exception ex) { Log.Write("Listing output devices failed", ex); }
                if (outputs.Count == 0) _hud.ShowMessage("AUDIO OUTPUT MODE", "No output device found", AlertAccent);
                else ShowOutputList($"AUDIO OUTPUT MODE{position}", outputs, current);
                break;
            case DialMode.Mic:
                _micLevel = _mixer.GetMicLevel();
                string level = _micLevel >= 0 ? $"{_micLevel}%" : "no microphone found";
                _hud.ShowMessage("MIC VOLUME MODE", $"Dial controls the microphone ({level}){position}", MicAccent);
                break;
            default:
                string how = _config.MasterVolumeMethod == MasterVolumeMethod.Direct ? "this app" : "Windows";
                string detail = holding
                    ? $"Release the button to go back to {(_hook.SpotifyOn ? "Spotify / YouTube" : DialModes.Name(_hook.Mode))}"
                    : $"Dial controls master volume ({how}){position}";
                _hud.ShowMessage("MASTER VOLUME MODE", detail, MasterAccent);
                break;
        }
    }

    /// <summary>"  ·  mode 2 of 3" when the mode is part of a cycle of more than one mode.</summary>
    private string CyclePosition(DialMode mode)
    {
        var order = CycleOrder;
        int index = order.ToList().IndexOf(mode);
        return index >= 0 && order.Count > 1 ? $"  ·  mode {index + 1} of {order.Count}" : "";
    }

    // ---- Bypass ---------------------------------------------------------------------

    private void ToggleBypass()
    {
        CancelPicker();
        ApplyOutput(announce: false);
        _bypassed = !_bypassed;
        _hook.Bypassed = _bypassed;
        UpdateIndicators();

        string hotkey = string.IsNullOrWhiteSpace(_config.BypassHotkey) ? "the tray menu" : _config.BypassHotkey;
        if (_bypassed)
            _hud.ShowMessage("CHATMIX PAUSED", $"Volume keys control Windows  ·  {hotkey} to resume", AlertAccent);
        else
        {
            string dial = _hook.SpotifyOn ? "Dial controls Spotify + YouTube"
                : _hook.Mode == DialMode.ChatMix ? $"Dial controls Game / Chat  ·  {ChatMix.Describe(_mixer.Balance)}"
                : $"Dial is in {DialModes.Name(_hook.Mode)}";
            _hud.ShowMessage("CHATMIX ACTIVE", dial, HudOverlay.Theme.ActiveAccent);
        }
    }
}
