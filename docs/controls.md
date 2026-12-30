# Controls and buttons

[Back to the README](../README.md)

## First run

The app asks what sends your volume keys:

- **A volume knob or dial**: pressing the knob (Mute) switches modes.
- **Volume keys on a keyboard**: Mute keeps muting Windows, and **Scroll Lock** switches modes (you can reassign it).
- **A Ulanzi D100H**: like a knob, plus its side buttons (see [Ulanzi D100H](#ulanzi-d100h)).

You can change all of this later in **Settings…**. If you're updating from an earlier version, your settings stay
as they are and you won't be asked.

The app can't tell a knob from a keyboard's own volume keys, so both control it. A knob that only
changes the volume through its own software, or is its own sound card, may not send these keys at all;
**Diagnostics → Log Keys** in the tray menu shows whether it does.

## Controls

### Wheel / dial

| Input                         | Action                                                       |
|-------------------------------|--------------------------------------------------------------|
| Turn the dial                 | Whatever the current mode does (see [Dial modes](dial-modes.md))|
| Press the knob (Mute)         | Cycle to the next dial mode, unless you left Mute to Windows; see [`WheelPress`](dial-modes.md#knob-press-and-mode-switching). In GrooveBox mode, with Four on the Floor in front, switch between filter and squelch. In Media Scrub, switch to Master Volume and back |
| Dial buttons (once assigned)  | Cycle modes, open the Mode Picker, jump to a mode, hold for master, or pause |

### Keyboard

| Input                         | Action                                                       |
|-------------------------------|--------------------------------------------------------------|
| Volume Up / Down              | Same as turning the dial: whatever the current mode does     |
| Mute                          | Mutes Windows as usual (when you chose *Volume keys on a keyboard*) |
| **Scroll Lock**               | Cycle to the next dial mode. Assigned automatically when you choose *Volume keys on a keyboard* on first run; change it under **Dial Buttons** |
| **Ctrl + Alt + M**            | Pause / resume the hook (the keys control Windows again)    |

### Either

| Input                         | Action                                                       |
|-------------------------------|--------------------------------------------------------------|
| Left-click tray icon          | Show the HUD with the current balance                        |

## Assigning buttons

Nothing is assigned on a fresh config. You assign extra keys and buttons by pressing them:

1. Right-click the tray icon → **Dial Buttons** → pick an action, e.g.
   **Assign: Cycle Dial Mode…**
2. The HUD says *Press a key or button*. Press it (Esc cancels).
3. The HUD confirms, e.g. `F13 → Cycle Dial Mode`.

**Settings… → Buttons** does the same and can also remove single assignments. **Dial Buttons → Clear All
Assignments** removes them all and puts the dial back in ChatMix.

Available actions:

| Action                          | What the button does                                       |
|---------------------------------|------------------------------------------------------------|
| Cycle Dial Mode                 | Each press steps to the next mode and wraps around (order set by `CycleModes`) |
| ChatMix mode / Master Volume mode | Always goes to that mode (handy with two buttons)        |
| Hold for Master Volume          | Master Volume while held, back to the mode you were in on release (like Shift) |
| Spotify / YouTube (click on / off) | Click once: the dial changes the volume of Spotify and your browser, whichever is playing, or both if both are. Windows has one volume per browser, so this affects every tab, not just YouTube. Works in every mode, and closes the Mode Picker if it's open. Click again to go back, or choose a mode (knob press, Mode Picker or tray menu). The D100H preset assigns **Ctrl+Z** (its lower-right side button) to this |
| Mode Picker (hold + turn)       | Hold the button and turn the dial to choose a mode, release to apply. If the button only sends a quick tap (the D100H's buttons may), the picker stays open instead: turn to choose, then tap the button again (or press the knob) to apply. It also applies itself after 5 idle seconds. The D100H preset assigns **Ctrl+Y** (its Redo button) to this |
| Pause / Bypass Hook             | Same as Ctrl+Alt+M; works even while paused                |
| Reset to Center                 | ChatMix balance back to 100% / 100%. Greyed out while paused. The D100H preset assigns **Ctrl+V** (its top-left side button) to this |
| Reset to Center (2 buttons)     | **Dial Buttons → Assign: Reset to Center (2 buttons)…**, then press the two buttons in turn. Pressing both within `ChordWindowMs` (400 ms) resets the balance. Both buttons are swallowed while the combo exists, so use two buttons you don't need on their own. Exception: a button that also has its own assignment (e.g. Ctrl+Y as Mode Picker) keeps it, and only counts toward the combo when pressed second |

### Ulanzi D100H

**Dial Buttons → Use Ulanzi D100H Preset** (or **Settings… → Buttons → Use D100H Preset**) assigns Ctrl+Y →
Mode Picker, Ctrl+V → Reset to Center and Ctrl+Z → Spotify / YouTube, and removes any other assignments and combos. It also turns on
`DialShortcutMaxGapMs`: the side buttons send Ctrl+C / V / Y / Z just like a keyboard does, only faster, and that's
how the app tells them apart. It's off by default because a macro key on another device can be just as fast.

The app swallows assigned keys so they don't also reach the game. Buttons it recognizes as coming from a
dial (Windows marks their keys as *injected*, or the D100H option above is on) are saved as **dial only**
(`"DialOnly": true`). They only react to the dial, which means you can put a mode switch on a side button that sends Ctrl+C,
and Ctrl+C on your keyboard still copies. One exception: other software that injects the same
shortcut (AutoHotkey scripts, remote desktop, clipboard and password managers) would also trigger it. A key on
an ordinary keyboard works too, but Ctrl / Alt / Win shortcuts are refused, because assigning one would break it
everywhere. If the HUD says *No button
detected* after 10 seconds, that button doesn't send anything Windows can see without Ulanzi Studio.
Media keys like Play/Pause and combos like `Ctrl+Shift+F1` work.

If something isn't reacting, use **Diagnostics → Log Keys** in the tray menu to see exactly what the dial
sends. Windows delivers the D100H's keys as *injected* input (they come through a Windows service rather than
a keyboard driver), so the app accepts injected keys.
