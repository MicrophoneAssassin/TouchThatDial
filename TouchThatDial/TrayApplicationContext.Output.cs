namespace TouchThatDial;

// Audio Output mode.
internal sealed partial class TrayApplicationContext
{
    private readonly System.Windows.Forms.Timer _outputTimer = new() { Interval = 1_200 }; // switch once the dial rests
    private IReadOnlyList<OutputDevice>? _outputs; // non-null while a turn is waiting to be applied
    private int _outputIndex;
    private DialMode _beforeOutput; // the mode Audio Output was entered from; picking an output goes back to it

    // ---- Audio Output mode --------------------------------------------------------------

    /// <summary>
    /// Highlights the next / previous output. Windows only switches once the dial rests, so passing over a device
    /// doesn't select it.
    /// </summary>
    private void StepOutput(int direction)
    {
        _outputTimer.Stop();
        if (_outputs is null)
        {
            try { (_outputs, _outputIndex) = OutputSwitcher.List(); }
            catch (Exception ex) { Log.Write("Listing output devices failed", ex); }
        }
        if (_outputs is null || _outputs.Count == 0)
        {
            _outputs = null;
            _hud.ShowMessage("AUDIO OUTPUT", "No output device found", AlertAccent);
            return;
        }

        int count = _outputs.Count;
        _outputIndex = _outputIndex < 0 ? 0 : (_outputIndex + direction + count) % count;
        ShowOutputList("AUDIO OUTPUT  ·  stop turning to switch", _outputs, _outputIndex);
        _outputTimer.Start();
    }

    /// <summary>Shows every output with one highlighted, and leaves the list up long enough to read and keep turning.</summary>
    private void ShowOutputList(string title, IReadOnlyList<OutputDevice> outputs, int index)
    {
        const int rows = HudOverlay.PickerVisibleRows;
        int top = Math.Clamp(index - rows / 2, 0, Math.Max(0, outputs.Count - rows));
        _hud.ShowList(title, outputs.Select(d => d.Name).ToList(), index, top, OutputAccent, holdMs: 5_000);
    }

    /// <summary>
    /// Switches Windows to the highlighted output and puts the dial back in the mode it was in before Audio Output
    /// (a no-op if none is waiting). If switching fails the dial stays in Audio Output, to try another.
    /// </summary>
    private void ApplyOutput(bool announce)
    {
        _outputTimer.Stop();
        if (_outputs is null) return;
        var device = _outputs[_outputIndex];
        _outputs = null;
        OutputSwitcher.RefreshNames(); // picks up renamed devices for next time
        try
        {
            OutputSwitcher.SetDefault(device.Id);
        }
        catch (Exception ex)
        {
            Log.Write($"Switching output to {device.Name} failed", ex);
            _hud.ShowMessage("AUDIO OUTPUT", $"Couldn't switch to {device.Name}", AlertAccent);
            return;
        }
        _mixer.CheckDevices(); // Windows' own report of the change may come a moment later
        SafePoll(); // give apps on the new device the ChatMix blend right away
        if (_hook.Mode == DialMode.Output)
        {
            if (_beforeOutput == DialMode.App) _appLevel = -1; // a different app may be in front by now
            _hook.Mode = _beforeOutput;
            ClaimMediaKeys();
        }
        UpdateIndicators();
        if (announce) _hud.ShowMessage("OUTPUT SWITCHED", $"{device.Name}  ·  dial is back in {DialModes.Name(_hook.Mode)}", OutputAccent);
    }
}
