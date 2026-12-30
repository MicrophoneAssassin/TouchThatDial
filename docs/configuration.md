# Settings and configuration

[Back to the README](../README.md)

## Settings window

**Settings…** in the tray menu opens a window (with a live preview of the HUD) where you can:

- pick a theme for the HUD and tray icon (Dark, Light, High Contrast, Neon, Synthwave,
  Retro LCD, Terminal, Frosted Glass, Walnut), a HUD shape and font, and how see-through the HUD panel is (opacity,
  20-100%, default 90%; text and accents stay solid);
- make the Settings window and tray menu light or dark, or follow Windows;
- choose what pressing the knob does, which modes it and the Mode Picker offer, and whether the dial goes
  back to its default mode (ChatMix while you're in a Discord voice chat, otherwise Master Volume) after being left idle (never from Media Scrub, or from GrooveBox mode while Four on the Floor is in front);
- assign buttons, or load the D100H preset;
- pick the ChatMix Game and Chat colors (colors you pick win over the theme's own pair);
- make Discord's message sounds softer while another app is in front ([below](#softer-discord-sounds));
- set how far the dial turns to reach 100% Game or 100% Chat. Type the number of detents, or click
  **Measure with the Dial** and turn the dial across the range you want; press the knob or click
  **Done** to stop counting. The dial changes no volume while measuring.

## config.json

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
  "AppTheme": "System",            // Settings window and tray menu: System | Light | Dark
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
  "RestoreVolumesOnExit": true     // undo the balance on exit
}
```

The app writes the current balance to `state.json` in the same folder, so it never overwrites your
edits to `config.json`. Errors are logged to `log.txt` in the same folder.

## Softer Discord sounds

**Settings… → Discord** turns Discord's message sounds down while you're in another app, and back up when you switch
to Discord. The level you pick is a share of the volume they'd have otherwise, so the ChatMix balance still counts.
Discord's other sounds (the incoming call ring, videos in chat) come from the same place in Windows, so they get
softer too. Voice chat has its own volume there and isn't touched.

## Start with Windows and shortcuts

Turn on **Start with Windows** in the tray menu. **Show in Start Menu** adds a shortcut so you can launch the app
from Start (it is added once automatically; unticking it sticks), and **Desktop Shortcut** puts one on the desktop.
If you move the exe later, it updates its startup entry and shortcuts the next time it runs.

## Behavior notes

- **Game Source**: by default every app that plays audio is in the Game bucket, except Chat apps,
  ignored apps and Windows system sounds. Pick a single process from the **Game Source** submenu to
  attenuate only that app.
- When balance is 0, managed apps are at their full level: 100%, or the level you gave them with the dial
  (App Volume, Spotify / YouTube). Windows remembers per-app volumes, which is why apps are put back to that
  level when you exit.
- The HUD is a layered, click-through, `WS_EX_NOACTIVATE` window. It never takes focus and shows over
  borderless and windowed-fullscreen games. Like any overlay, it can't show over a game in
  *exclusive* fullscreen; the audio still changes.

## Fonts

The HUD font list has Segoe UI, Bahnschrift and Cascadia Mono from Windows, plus fonts built into the
app, all under the SIL Open Font License; the license texts are in
[TouchThatDial/Fonts](../TouchThatDial/Fonts): Atkinson Hyperlegible, Poppins, Chakra Petch, Bebas Neue,
Audiowide (Neon), Righteous (Synthwave), Press Start 2P (Retro LCD) and VT323 (Terminal).
