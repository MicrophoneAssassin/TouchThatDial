# Touch That Dial

Windows tray app (C#, .NET 8, WinForms, NAudio) that turns volume keys into a Game / Chat mix and other dial modes.

Where things are in the code: `docs/code-layout.md`. Read it when you need to find a file.

## Docs (read these; don't repeat them here)

- `README.md`: what it is, download, links
- `docs/controls.md`: inputs, buttons, D100H preset
- `docs/dial-modes.md`: behavior of every mode
- `docs/configuration.md`: `config.json` keys, settings, behavior notes, fonts
- `docs/building.md`: run and publish
- `QUICKSTART.md` (D100H users), `GALLERY.md` (screenshots), `PLAN.md` (mode roadmap; may lag the code)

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
- Adding a `DialMode`: follow the checklist in `docs/code-layout.md`.

## Releases

Version is `<Version>` in `TouchThatDial.csproj`. GitHub releases are tagged `v<version>` and carry
`TouchThatDial-<version>-win-x64.exe` (framework-dependent) and `-win-x64-standalone.exe` (self-contained).
