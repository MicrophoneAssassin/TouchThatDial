<p align="center">
  <img src="assets/banner.png" alt="Touch That Dial: an MS Paint drawing of a volume knob between GAME and CHAT" width="100%">
</p>

# Touch That Dial

A tiny Windows 11 tray app that turns any knob that sends the media **Volume Up / Volume Down / Mute**
keys (a keyboard knob, a USB volume dial, a Ulanzi D100H in standalone mode) into a SteelSeries Arctis-style **Game / Chat
ChatMix** crossfader. It uses the per-app volume sliders of Windows itself (WASAPI sessions), so no
virtual audio devices or drivers are needed.

## Screenshots

<p align="center">
  <img src="assets/screenshots/hud.png" alt="The ChatMix HUD: Game 100%, Chat 62%" width="420">
  <img src="assets/screenshots/mode-picker.png" alt="The dial mode picker" width="300">
</p>

<p align="center">
  <img src="assets/screenshots/settings-appearance.png" alt="Settings window with HUD themes" width="560">
</p>

<p align="center">
  <a href="GALLERY.md">See every theme, font, mode and settings page in the gallery</a>
</p>

## Download

Get the latest exe from [Releases](https://github.com/MicrophoneAssassin/TouchThatDial/releases/latest):
`TouchThatDial-<version>-win-x64.exe` needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0);
the `-standalone` exe needs nothing.

Got a Ulanzi D100H? Start with the [D100H quickstart](QUICKSTART.md).

## First run

The app asks what sends your volume keys:

- **A volume knob or dial**: pressing the knob (Mute) switches modes.
- **Volume keys on a keyboard**: Mute keeps muting Windows, and **Scroll Lock** switches modes (you can reassign it).
- **A Ulanzi D100H**: like a knob, plus its side buttons (see **Ulanzi D100H** below).

You can change all of this later in **Settings…**. If you're updating from an earlier version, your settings stay
as they are and you won't be asked.

The app can't tell a knob from a keyboard's own volume keys, so both control it. A knob that only
changes the volume through its own software, or is its own sound card, may not send these keys at all;
**Diagnostics → Log Keys** in the tray menu shows whether it does.

## Controls

### Wheel / dial

| Input                         | Action                                                       |
|-------------------------------|--------------------------------------------------------------|
| Turn the dial                 | Whatever the current mode does (see **Dial modes** below)    |
| Press the knob (Mute)         | Cycle to the next dial mode, unless you left Mute to Windows; see `WheelPress`. In GrooveBox mode, with Four on the Floor in front, switch between filter and squelch. In Media Scrub, switch to Master Volume and back |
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

## Dial modes

The dial is in **ChatMix** while you're in a Discord voice chat and in **Master Volume** otherwise, and moves between the
two when you join or leave. It can tell because Discord is using a microphone, so listening in without one doesn't count.
If you've switched to any other mode, it stays there.

| Mode              | Turning the dial…                                                         | Tray knob |
|-------------------|---------------------------------------------------------------------------|-----------|
| **ChatMix**       | Left moves the balance toward **Game** (Chat gets quieter), right toward **Chat** (Game gets quieter) | Pointer shows the balance, in the Game or Chat color |
| **Master Volume** | Changes Windows volume, as if the app weren't running (see `MasterVolumeMethod`). If Windows doesn't respond, e.g. right after signing in, the app changes it itself | Master color (green in Dark), pointer follows the level |
| **Mic Volume**    | Changes the default microphone's level                                    | Chat color, pointer follows the level |
| **Media Scrub**   | Seeks back / forward in the current player (below)                        | Game color |
| **App Volume**    | Changes only the foreground app's volume (its slider in the Windows Volume Mixer). The HUD names the app, or says so if it isn't playing audio | App color (amber in Dark), pointer follows the level |
| **Audio Output**  | Lists your speakers, headphones and other outputs on the HUD, starting at the current one; turning steps through them. Windows switches when you stop turning for a moment, and the dial goes back to the mode it was in before | Two pointers, like a selector switch |
| **GrooveBox**     | Works the squelch pad in Four on the Floor, a separate groovebox app: right opens the filter, left closes it, 5% per detent. Pressing the knob or the top middle button switches the dial between filter and squelch. Off by default (below) | Blue, a low-pass curve instead of a pointer |
| **Statsquatch**   | Steps the second panel of the Statsquatch strip, a separate app, through its screens: right for the next, left for the previous. Off by default (below) | App color, three bars instead of a pointer |

**Audio Output** changes the Windows default output device. If you use a separate *default communications
device* for voice chat, that one stays as it is; otherwise it moves along. Apps set to a specific output
in their own settings or in Windows' Volume Mixer don't move.

**GrooveBox** types `+` or `-` (filter), or `'` or `;` (squelch), into Four on the Floor, and only while that is the window in front. Otherwise it
types nothing and the HUD says so. The knob press and the Mode Picker leave this mode out until you tick it in
**Settings… → Dial modes**; **Dial Mode** in the tray menu always has it.

In this mode, with Four on the Floor in front, the D100H's three top buttons work it too: previous pattern, switch
between filter and squelch, and next pattern. So do the media keys on a keyboard. Otherwise they all stay normal media keys. A top button you've
assigned to something else keeps that job.

Pressing the knob there also switches between filter and squelch instead of cycling modes. To leave the mode, use the Mode
Picker or the tray menu, or press the knob with another window in front. If you left Mute to Windows, the knob press still mutes.

**Statsquatch** works whichever window is in front. The HUD says so if the strip is closed, hidden behind a full-screen
window, or too narrow for a second panel. Like GrooveBox, the knob press and the Mode Picker leave it out until you
tick it in **Settings… → Dial modes**.

**Media Scrub** picks how to seek from the foreground app:

- **Browsers** (YouTube): seeks through the browser's Windows media session, 5 s per detent, 10 s when you
  turn quickly. If the browser doesn't offer that, it sends J / L (10 s), which YouTube understands.
- **VLC**: Shift + Left / Right (short jump), Alt + Left / Right (medium jump) when you turn quickly.
- **Anything else**, e.g. Spotify: seeks through the Windows media session (the one the volume
  flyout shows), so it works without focus: 5 s per detent, 10 s when you turn quickly.

By default, pressing the knob cycles to the next mode, so it can get you back to ChatMix (GrooveBox is the exception, above).
In **Media Scrub** it goes to Master Volume instead, and the next press goes back to scrubbing, so you can change the
volume of what you're watching. Use the Mode Picker, a **Cycle Dial Mode** button or the tray menu to pick another mode.
If neither of those buttons is assigned, the knob press cycles modes there too.

Which modes the knob press and **Cycle Dial Mode** buttons step through, and which ones the Mode Picker lists, is set
in **Settings… → Dial modes**; **Dial Mode** in the tray menu always lists every mode. To reset the balance to
center, use **Reset to Center** in the tray menu or assign the **Reset to Center** action to a dial
button. Set `"WheelPress": "ResetBalance"` to get the old behaviour back: the knob press resets to center
in ChatMix and mutes in Master Volume. `"PassThrough"` leaves Mute to Windows in every mode. You can also pick
these in **Settings… → Dial modes**.

## Assigning buttons

Nothing is assigned on a fresh config. You assign extra keys and buttons by pressing them:

1. Right-click the tray icon → **Dial Buttons** → pick an action, e.g.
   **Assign: Cycle Dial Mode…**
2. The HUD says *Press a key or button*. Press it (Esc cancels).
3. The HUD confirms, e.g. `F13 → Cycle Dial Mode`.

Available actions:

| Action                          | What the button does                                       |
|---------------------------------|------------------------------------------------------------|
| Cycle Dial Mode                 | Each press steps to the next mode and wraps around (order set by `CycleModes`) |
| ChatMix mode / Master Volume mode | Always goes to that mode (handy with two buttons)        |
| Hold for Master Volume          | Master Volume while held, back to ChatMix on release (like Shift) |
| Spotify / YouTube (click on / off) | Click once: the dial changes the volume of Spotify and your browser, whichever is playing, or both if both are. Windows has one volume per browser, so this affects every tab, not just YouTube. Works in every mode, and closes the Mode Picker if it's open. Click again to go back, or choose a mode (knob press, Mode Picker or tray menu). The D100H preset assigns **Ctrl+Z** (its lower-right side button) to this |
| Mode Picker (hold + turn)       | Hold the button and turn the dial to choose a mode, release to apply. If the button only sends a quick tap (the D100H's buttons may), the picker stays open instead: turn to choose, then tap the button again (or press the knob) to apply. It also applies itself after 5 idle seconds. The D100H preset assigns **Ctrl+Y** (its Redo button) to this |
| Pause / Bypass Hook             | Same as Ctrl+Alt+M; works even while paused                |
| Reset to Center                 | ChatMix balance back to 100% / 100%. The D100H preset assigns **Ctrl+V** (its top-left side button) to this |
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

The curve is the one Arctis headsets use: at the center both sides are at 100%; moving the dial only
ever *lowers* the other side (`-30` → Game 100% / Chat 70%).

## Build and run

You need the .NET 8 SDK.

```powershell
cd TouchThatDial
dotnet run -c Release
```

To get a single exe you can keep anywhere (needs the .NET 8 Desktop Runtime on the machine):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Add `--self-contained true` instead if you want an exe that runs without any runtime installed
(about 150 MB).

Then turn on **Start with Windows** from the tray menu. If you move the exe later, it updates its
startup entry the next time it runs. **Show in Start Menu** adds a shortcut so you can launch it
from Start.

## Configuration

**Settings…** in the tray menu opens a window (with a live preview of the HUD) where you can:

- pick a theme for the HUD and tray icon (Dark, Light, High Contrast, Neon, Synthwave,
  Retro LCD, Terminal, Frosted Glass, Walnut), a HUD shape and font, and how see-through the HUD panel is (opacity,
  20-100%, default 90%; text and accents stay solid);
- choose what pressing the knob does, which modes it and the Mode Picker offer, and whether the dial goes
  back to its default mode (ChatMix while you're in a Discord voice chat, otherwise Master Volume) after being left idle (never from Media Scrub, or from GrooveBox mode while Four on the Floor is in front);
- assign buttons, or load the D100H preset;
- pick the ChatMix Game and Chat colors (these win over the theme's own pair);
- make Discord's message sounds softer while another app is in front (below);
- set how far the dial turns to reach 100% Game or 100% Chat. Type the number of detents, or click
  **Measure with the Dial** and turn the dial across the range you want; press the knob or click
  **Done** to stop counting. The dial changes no volume while measuring.

Everything is stored in `%APPDATA%\TouchThatDial\config.json`. The app creates the file on first run. Open it
from **Edit Config…** in the tray menu and apply your edits with **Reload Config**. Comments and
trailing commas are allowed.

```jsonc
{
  "ConfigVersion": 1,              // written by the app; leave it alone
  "Step": 5,                       // balance change per detent (1-50), used when DetentsToFull is null
  "DetentsToFull": null,           // detents from center to 100% (1-200); set by Settings… → Measure
  "GameColor": "#00A5A8",          // ChatMix Game color (HUD and tray icon)
  "ChatColor": "#7B2FBE",          // ChatMix Chat color
  "Theme": "Dark",                 // Dark | Light | High Contrast | Neon | Synthwave | Retro LCD | Terminal | Frosted Glass | Walnut
  "Shape": "Theme",                // HUD outline: Theme | Pill | Rounded | Square | Cut
  "Font": "Theme",                 // HUD font: Theme, or a name from Settings → HUD font (e.g. "VT323", "Poppins")
  "HudOpacity": 90,                // HUD panel opacity in percent (20-100)
  "InvertDirection": false,        // swap which way is Game / Chat
  "ChatProcesses": ["Discord", "DiscordPTB", "DiscordCanary", "ms-teams", "Teams", "Zoom", "Slack", "Mumble", "TeamSpeak", "ts3client_win64"],
  "IgnoreProcesses": ["explorer", "svchost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SystemSettings", "audiodg"],
  "DiscordBackgroundVolume": 100,  // volume of Discord's message sounds while another app is in front, in percent (0-100); 100 = leave them alone
  "GameProcess": null,             // null = "All Other Apps (Auto)", or e.g. "cs2"
  "BypassHotkey": "Ctrl+Alt+M",    // "" to disable
  "ButtonBindings": [              // empty by default; these three are the D100H preset. Use Dial Buttons → Assign…, or edit by hand
    { "Key": "Ctrl+Y", "Action": "ModePicker", "DialOnly": true },
    { "Key": "Ctrl+V", "Action": "ResetBalance", "DialOnly": true },
    { "Key": "Ctrl+Z", "Action": "ToggleSpotify", "DialOnly": true } // CycleMode | ChatMixMode | MasterMode | HoldForMaster | ToggleSpotify | ModePicker | TogglePause | ResetBalance
  ],
  "ChordBindings": [              // two-button combos, e.g. { "KeyA": "Ctrl+C", "KeyB": "Ctrl+V", "Action": "ResetBalance", "DialOnly": true }
  ],
  "ChordWindowMs": 400,            // both buttons must go down within this many ms (50-2000)
  "DialShortcutMaxGapMs": 0,       // a Ctrl+key whose key follows Ctrl within this many ms counts as the dial's side button, not your keyboard (0-200); 0 = off, D100H preset = 35
  "CycleModes": null,              // modes CycleMode steps through: ChatMix | Master | Mic | Media | App | Output | GrooveBox | Statsquatch; null = all but the last two
  "PickerModes": null,             // modes the Mode Picker lists (same names); null = all but GrooveBox and Statsquatch
  "MasterVolumeMethod": "PassThrough", // PassThrough | Direct
  "WheelPress": "CycleMode",       // CycleMode | ResetBalance (old behaviour: reset / mute) | PassThrough (Mute stays with Windows)
  "MasterAfterIdleSeconds": 0,     // back to the default mode after the dial is left alone this many seconds (not from Media Scrub); 0 = never
  "ShiftForMasterVolume": false,   // true = Shift + turn also controls master volume
  "MasterVolumeStep": 2,           // used when MasterVolumeMethod = Direct
  "ShowHud": true,
  "HudTimeoutMs": 1500,
  "HudFadeMs": 250,
  "HudBottomOffset": 140,
  "SessionRefreshMs": 2000,        // how quickly newly launched apps pick up the blend
  "ScanAllOutputDevices": false,   // true if Discord outputs to a different device than your game
  "RestoreVolumesOnExit": true     // put attenuated apps back to 100% on exit
}
```

The app writes the current balance to `state.json` in the same folder, so it never overwrites your
edits to `config.json`. Errors are logged to `log.txt` in the same folder.

### Softer Discord sounds

**Settings… → Discord** turns Discord's message sounds down while you're in another app, and back up when you switch
to Discord. The level you pick is a share of the volume they'd have otherwise, so the ChatMix balance still counts.
Discord's other sounds (the incoming call ring, videos in chat) come from the same place in Windows, so they get
softer too. Voice chat has its own volume there and isn't touched.

### Master volume method

- **PassThrough** (default): in Master Volume mode the keys go to Windows unchanged, so the normal
  volume flyout appears. If Windows doesn't act on them, the app changes the volume without showing its HUD.
- **Direct**: the app changes the default device's master volume and shows it in its own HUD,
  with your theme.

You can also choose this in **Settings… → Dial modes → Master Volume display**.

Shift + turn no longer controls master volume by default. Set `ShiftForMasterVolume` to `true` to
turn it back on alongside the buttons.

## Notes

- **Game Source**: by default every app that plays audio is in the Game bucket, except Chat apps,
  ignored apps and Windows system sounds. Pick a single process from the **Game Source** submenu to
  attenuate only that app.
- When balance is 0, managed apps are set to 100%. Windows remembers per-app volumes, which is why
  apps are put back to 100% when you exit.
- The HUD is a layered, click-through, `WS_EX_NOACTIVATE` window. It never takes focus and shows over
  borderless and windowed-fullscreen games. Like any overlay, it can't show over a game in
  *exclusive* fullscreen; the audio still changes.
- Windows delivers the D100H's keys as *injected* input (they come through a Windows service rather
  than a keyboard driver), so the hook accepts injected keys. If something isn't reacting, use
  **Diagnostics → Log Keys** in the tray menu to see exactly what the dial sends.

## Fonts

The HUD font list has Segoe UI, Bahnschrift and Cascadia Mono from Windows, plus fonts built into the
app, all under the SIL Open Font License; the license texts are in
[TouchThatDial/Fonts](TouchThatDial/Fonts): Atkinson Hyperlegible, Poppins, Chakra Petch, Bebas Neue,
Audiowide (Neon), Righteous (Synthwave), Press Start 2P (Retro LCD) and VT323 (Terminal).
