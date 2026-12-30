<p align="center">
  <img src="assets/banner.png" alt="Touch That Dial: an MS Paint drawing of a volume knob between GAME and CHAT" width="100%">
</p>

# Touch That Dial

A tiny Windows 11 tray app that turns any knob that sends the media **Volume Up / Volume Down / Mute**
keys (a keyboard knob, a USB volume dial, a Ulanzi D100H in standalone mode) into a SteelSeries Arctis-style **Game / Chat
ChatMix** crossfader. It uses the per-app volume sliders of Windows itself (WASAPI sessions), so no
virtual audio devices or drivers are needed.

<p align="center">
  <img src="assets/screenshots/hud.png" alt="The ChatMix HUD: Game 100%, Chat 62%" width="420">
</p>

The dial can also control master, microphone or single-app volume, scrub media, and switch audio outputs.
See the [gallery](GALLERY.md) for every theme, font, mode and settings page.

## Download and run

1. Get the latest exe from [Releases](https://github.com/MicrophoneAssassin/TouchThatDial/releases/latest):
   - `TouchThatDial-<version>-win-x64-standalone.exe` needs nothing else.
   - `TouchThatDial-<version>-win-x64.exe` is smaller and needs the
     [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Open it and say what sends your volume keys: a knob or dial, keyboard volume keys, or a Ulanzi D100H.
3. Turn the dial to balance game and chat. Right-click the tray icon for everything else.

Got a Ulanzi D100H? Start with the [D100H quickstart](QUICKSTART.md).

## Good to know

- With a knob, pressing it switches dial modes. With keyboard volume keys, **Scroll Lock** does.
- **Ctrl + Alt + M** pauses the app, so the keys control Windows again.
- The app can't tell a knob from a keyboard's own volume keys, so both control it. A knob that only changes
  the volume through its own software, or is its own sound card, may not send these keys at all;
  **Diagnostics → Log Keys** in the tray menu shows whether it does.

## More

| Page | What's in it |
|------|--------------|
| [Controls and buttons](docs/controls.md) | First run, dial and keyboard controls, assigning buttons, the D100H preset |
| [Dial modes](docs/dial-modes.md) | What each mode does, and how the dial switches between them |
| [Settings and configuration](docs/configuration.md) | Settings window, `config.json`, Discord sounds, startup, fonts |
| [Building from source](docs/building.md) | Run it or publish your own exe |
