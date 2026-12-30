# Touch That Dial

Windows tray app (C#, .NET 8, WinForms, NAudio) that turns volume keys into a Game / Chat mix and other dial modes.

## Docs (read these; don't repeat them here)

- `README.md`: what it is, download, links
- `docs/controls.md`: inputs, buttons, D100H preset
- `docs/dial-modes.md`: behavior of every mode
- `docs/configuration.md`: `config.json` keys, settings, behavior notes, fonts
- `docs/building.md`: run and publish
- `QUICKSTART.md` (D100H users), `GALLERY.md` (screenshots), `PLAN.md` (mode roadmap; may lag the code)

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

## Build and test

```sh
cd TouchThatDial
dotnet build -c Release                                  # on Windows
dotnet build -c Release -p:EnableWindowsTargeting=true   # compile check on macOS / Linux
```

There are no automated tests. The app only runs on Windows, and hardware testing is done by the user.

## Gotchas

- The hook runs on its own thread. State shared with the UI thread is guarded by `_gate`; post work to the UI
  thread instead of doing it in the callback, which Windows drops if it is slow.
- Don't skip injected keys: the D100H's media keys arrive as injected. Anything the app types itself must not be
  a volume key, or it would loop.
- The D100H's side buttons look like keyboard Ctrl+C / V / Y / Z and are told apart only by timing
  (`DialShortcutMaxGapMs`).
- The defaults must stay generic (no buttons assigned). A `config.json` without `ConfigVersion` gets the old
  D100H defaults in `ConfigStore.ParseConfig`.
- New settings need a default, a clamp in `AppConfig.Normalize`, and a line in `docs/configuration.md`.
- A new `DialMode` goes at the end of the enum and joins the knob cycle and Mode Picker unless
  `DialModes.Default` leaves it out. It also needs `DialModes.Name`, `DialAction`s and a case in `KeyboardHook`,
  `OnDialAction`, `AnnounceMode`, `UpdateIndicators`, `TrayIconRenderer`, the description in `SettingsForm`,
  and `docs/dial-modes.md`.

## Releases

Version is `<Version>` in `TouchThatDial.csproj`. GitHub releases are tagged `v<version>` and carry
`TouchThatDial-<version>-win-x64.exe` (framework-dependent) and `-win-x64-standalone.exe` (self-contained).
