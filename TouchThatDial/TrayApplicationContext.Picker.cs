namespace TouchThatDial;

// The Mode Picker list.
internal sealed partial class TrayApplicationContext
{
    private readonly System.Windows.Forms.Timer _pickerTimeout = new() { Interval = 5_000 }; // idle picker confirms itself
    private bool _pickerActive;
    private bool _pickerStuck; // opened by a tap rather than a hold
    private int _pickerIndex;
    private int _pickerTop; // first visible row of the picker list

    // ---- Mode picker (hold a ModePicker button and turn the dial) ------------------------

    private void OnPickerInput(PickerSignal signal)
    {
        if (_shutDown) return;
        var order = PickerOrder;
        switch (signal)
        {
            case PickerSignal.Open:
                ApplyOutput(announce: false); // don't let its message cover the picker
                _pickerActive = true;
                _pickerStuck = false;
                _pickerIndex = order.ToList().IndexOf(_hook.Mode); // -1 (no highlight) if the current mode isn't listed
                _pickerTop = 0;
                RestartPickerTimeout();
                ShowPicker();
                break;
            case PickerSignal.Next:
            case PickerSignal.Previous:
                if (!_pickerActive) return;
                _pickerIndex = signal == PickerSignal.Next ? (_pickerIndex + 1) % order.Count
                    : _pickerIndex <= 0 ? order.Count - 1 : _pickerIndex - 1;
                RestartPickerTimeout();
                ShowPicker();
                break;
            case PickerSignal.Stuck:
                if (!_pickerActive) return;
                _pickerStuck = true;
                RestartPickerTimeout();
                ShowPicker();
                break;
            case PickerSignal.Confirm:
                FinishPicker(closeHook: false); // the hook has already closed its own
                break;
        }
    }

    private void RestartPickerTimeout()
    {
        _pickerTimeout.Stop();
        _pickerTimeout.Start();
    }

    private void ShowPicker()
    {
        var order = PickerOrder;
        int rows = Math.Min(order.Count, HudOverlay.PickerVisibleRows);
        if (_pickerIndex < _pickerTop) _pickerTop = _pickerIndex;
        else if (_pickerIndex >= _pickerTop + rows) _pickerTop = _pickerIndex - rows + 1;
        _pickerTop = Math.Clamp(_pickerTop, 0, order.Count - rows);

        var names = order.Select(DialModes.Name).ToList();
        string title = _pickerStuck ? "PICK DIAL MODE  ·  tap again to confirm" : "PICK DIAL MODE  ·  release to confirm";
        _hud.ShowList(title, names, _pickerIndex, _pickerTop, MasterAccent, holdMs: 6_000);
    }

    /// <summary>Applies the highlighted mode and closes the picker (a no-op if it is already closed).</summary>
    private void FinishPicker(bool closeHook = true)
    {
        _pickerTimeout.Stop();
        if (!_pickerActive) return;
        _pickerActive = false;
        if (closeHook) _hook.ClosePicker();
        var order = PickerOrder;
        // Nothing highlighted: the current mode isn't listed and the dial wasn't turned, so stay in it.
        SetMode(_pickerIndex < 0 ? _hook.Mode : order[Math.Min(_pickerIndex, order.Count - 1)], announce: true);
    }

    private void CancelPicker()
    {
        _pickerTimeout.Stop();
        _pickerActive = false;
        _hook.ClosePicker();
    }

    private IReadOnlyList<DialMode> PickerOrder => DialModes.Resolve(_config.PickerModes);
}
