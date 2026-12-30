# Code layout

[Back to the README](../README.md)

## Code layout (`TouchThatDial/`)

- `Program.cs`: entry point, single instance
- `TrayApplicationContext*.cs`: the hub, one `partial class` split by responsibility:
  - `TrayApplicationContext.cs`: shared fields, HUD accent colors, constructor (wires events, builds the menu), first-run prompt
  - `.Dial.cs`: what a dial turn does per mode (`OnDialAction`), ChatMix balance
  - `.Modes.cs`: button presses, knob press, pause / bypass, mode switching, default mode, `AnnounceMode`
  - `.Picker.cs`: Mode Picker. `.Output.cs`: Audio Output mode
  - `.Buttons.cs`: Dial Buttons menu and learning a key
  - `.Menu.cs`: the rest of the tray menu (game source, shortcuts, log)
  - `.Config.cs`: save / reload / apply config, bindings, theme, opening Settings
  - `.Status.cs`: `UpdateIndicators` (tray icon, tooltip, status line), notifications
  - `.Lifecycle.cs`: polling, system events, shutdown
- `KeyboardHook.cs`: low-level hook; decides what each key does. `KeySpec.cs` parses key names
- `AudioMixer.cs`, `ChatMix.cs`: Core Audio sessions and the balance curve
- `AppConfig.cs`: `DialMode`, settings, presets, `config.json` / `state.json` / `log.txt`
- `HudOverlay.cs`, `HudTheme.cs`, `HudFonts.cs`, `WoodGrain.cs`, `TrayIconRenderer.cs`: visuals
- `SettingsForm.cs`, `Ui.cs`: Settings window and its controls
- `MediaScrub.cs`, `OutputSwitcher.cs`, `GrooveBox.cs`, `StatsquatchStrip.cs`, `DiscordSounds.cs`: per-feature helpers

Elsewhere: `tools/Banner` draws `assets/banner.png`; `tools/make-icon.ps1` draws `app.ico`.

## Adding a dial mode

- A new `DialMode` goes at the end of the enum and joins the knob cycle and Mode Picker unless
  `DialModes.Default` leaves it out. It also needs `DialModes.Name`, `DialAction`s and a case in `KeyboardHook`,
  `OnDialAction`, `AnnounceMode`, `UpdateIndicators`, `TrayIconRenderer`, the description in `SettingsForm`,
  and `docs/dial-modes.md`.
