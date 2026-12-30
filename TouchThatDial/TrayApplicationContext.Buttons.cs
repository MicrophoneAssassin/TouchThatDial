namespace TouchThatDial;

// Assigning dial buttons: the Dial Buttons menu and learning a key.
internal sealed partial class TrayApplicationContext
{
    private readonly System.Windows.Forms.Timer _learnTimeout = new() { Interval = 10_000 };

    private void RebuildButtonsMenu()
    {
        ClearMenu(_buttonsItem);
        var items = _buttonsItem.DropDownItems;
        bool anyAssigned = _config.ButtonBindings.Count > 0 || _config.ChordBindings.Count > 0;

        static string Source(bool dialOnly) => dialOnly ? " (dial only)" : " (KEYBOARD TOO)";
        if (!anyAssigned) items.Add(InfoItem("(no buttons assigned)"));
        foreach (var b in _config.ButtonBindings)
            items.Add(InfoItem($"{b.Key}{Source(b.DialOnly)}  →  {ButtonBinding.Describe(b.Action)}"));
        foreach (var c in _config.ChordBindings)
            items.Add(InfoItem($"{c.KeyA} + {c.KeyB}{Source(c.DialOnly)}  →  {ButtonBinding.Describe(c.Action)}"));

        items.Add(new ToolStripSeparator());
        foreach (ButtonAction action in Enum.GetValues<ButtonAction>())
        {
            if (action == ButtonAction.ToggleMode) continue; // legacy alias of CycleMode
            items.Add(new ToolStripMenuItem($"Assign: {ButtonBinding.Describe(action)}…", null, (_, _) => BeginLearn(action)));
        }
        items.Add(new ToolStripMenuItem("Assign: Reset to Center (2 buttons)…", null,
            (_, _) => BeginLearn(ButtonAction.ResetBalance, chord: true)));

        items.Add(new ToolStripSeparator());
        items.Add(new ToolStripMenuItem("Use Ulanzi D100H Preset (replaces all)", null, (_, _) => ApplyD100HPreset()));
        items.Add(new ToolStripMenuItem("Clear All Assignments", null, (_, _) => ClearBindings()) { Enabled = anyAssigned });
    }

    private ButtonAction _learnAction;
    private bool _learnChord;
    private string? _chordFirst;
    private bool _chordFirstDialOnly;

    private void BeginLearn(ButtonAction action, bool chord = false)
    {
        _learnAction = action;
        _learnChord = chord;
        _chordFirst = null;
        StartLearnPrompt(chord ? "PRESS THE FIRST BUTTON" : "PRESS A KEY OR BUTTON",
            $"Assigning: {ButtonBinding.Describe(action)}{(chord ? " (2 buttons)" : "")}  ·  Esc to cancel");
    }

    private void StartLearnPrompt(string title, string detail)
    {
        _hook.BeginLearn((spec, injected) => FinishLearn(spec, timedOut: false, dialOnly: injected));
        _learnTimeout.Stop();
        _learnTimeout.Start();
        _hud.ShowMessage(title, detail, HudOverlay.Theme.Neutral, holdMs: 10_000);
    }

    private void FinishLearn(string? spec, bool timedOut, bool dialOnly = false)
    {
        _learnTimeout.Stop();
        _hook.CancelLearn();

        if (spec is null)
        {
            _chordFirst = null;
            _hud.ShowMessage(timedOut ? "NO BUTTON DETECTED" : "CANCELLED",
                timedOut ? "It may not send a key Windows can see" : "No button was assigned",
                AlertAccent);
            return;
        }

        if (!dialOnly && string.Equals(spec, _config.BypassHotkey, StringComparison.OrdinalIgnoreCase))
        {
            _hud.ShowMessage("ALREADY IN USE", $"{spec} is the Pause / Bypass hotkey", AlertAccent);
            return;
        }

        // Not recognized as coming from a dial, so it may be the keyboard. Binding Ctrl/Alt/Win+key would swallow that
        // shortcut in every app (e.g. Ctrl+V), so refuse it.
        if (!dialOnly && KeySpec.IsShortcut(spec))
        {
            _chordFirst = null;
            _hud.ShowMessage("KEYBOARD SHORTCUT",
                $"Assigning {spec} would break it everywhere  ·  D100H? Use its preset first", AlertAccent);
            return;
        }

        if (_learnChord)
        {
            if (_chordFirst is null)
            {
                _chordFirst = spec;
                _chordFirstDialOnly = dialOnly;
                StartLearnPrompt("NOW PRESS THE SECOND BUTTON", $"First: {spec}  ·  Esc to cancel");
                return;
            }
            if (string.Equals(spec, _chordFirst, StringComparison.OrdinalIgnoreCase))
            {
                _chordFirst = null;
                _hud.ShowMessage("PICK TWO DIFFERENT BUTTONS", "Both presses were the same button", AlertAccent);
                return;
            }

            string keyA = _chordFirst;
            bool chordDialOnly = _chordFirstDialOnly && dialOnly;
            _chordFirst = null;
            UpdateConfigOnDisk(config =>
            {
                config.ChordBindings.RemoveAll(c => c.Action == _learnAction);
                config.ChordBindings.Add(new ChordBinding { KeyA = keyA, KeyB = spec, Action = _learnAction, DialOnly = chordDialOnly });
            });
            _hud.ShowMessage("2-BUTTON COMBO ASSIGNED", $"{keyA} + {spec}  →  {ButtonBinding.Describe(_learnAction)}", MasterAccent);
            return;
        }

        UpdateConfigOnDisk(config =>
        {
            config.ButtonBindings.RemoveAll(b => b.DialOnly == dialOnly && string.Equals(b.Key, spec, StringComparison.OrdinalIgnoreCase));
            config.ButtonBindings.Add(new ButtonBinding { Key = spec, Action = _learnAction, DialOnly = dialOnly });
        });
        string where = dialOnly ? "  (dial only — your keyboard is unaffected)" : "";
        _hud.ShowMessage("BUTTON ASSIGNED", $"{spec}  →  {ButtonBinding.Describe(_learnAction)}{where}", MasterAccent);
    }

    private void ClearBindings()
    {
        UpdateConfigOnDisk(config =>
        {
            config.ButtonBindings.Clear();
            config.ChordBindings.Clear();
        });
        if (_hook.Mode != DialMode.ChatMix) SetMode(DialMode.ChatMix, announce: true);
    }

    /// <summary>Assigns the D100H's side buttons (Ctrl+Y = Mode Picker, Ctrl+V = Reset, Ctrl+Z = Spotify / YouTube), replacing everything else.</summary>
    private void ApplyD100HPreset()
    {
        UpdateConfigOnDisk(config => config.ApplyD100HPreset());
        string list = string.Join(",  ", _config.ButtonBindings.Select(b => $"{b.Key} → {ButtonBinding.Describe(b.Action)}"));
        _hud.ShowMessage("D100H PRESET APPLIED", list, MasterAccent);
    }
}
