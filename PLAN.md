# Touch That Dial: Mode Roadmap

Reference this file in new chats ("see PLAN.md, start Phase N"). Each phase is one self-contained chat/session and ends in a commit. Update the status line when a phase lands.

Existing context: modes already include ChatMix and a Mode Picker (hold + turn). Relevant files: `AudioMixer.cs`, `ChatMix.cs`, `AppConfig.cs`, `SettingsForm.cs`, `HudOverlay.cs`, `HudTheme.cs`, `TrayIconRenderer.cs`, `TrayApplicationContext.cs`, `KeyboardHook.cs`. Dial input behavior: see memory notes (keys arrive injected, flags 0x11).

Model guidance: default to Sonnet 5.5; use Opus 5.5 only for the audio-session work in Phase 3 or when a phase gets stuck. These are suggestions, not requirements.

Conventions for every new mode:
- Add the mode to the mode enum/registry, with a HUD readout (`HudOverlay`/`HudTheme`) and a tray icon state (`TrayIconRenderer`).
- Persist any settings in `AppConfig`, and expose them in `SettingsForm` if user-facing.
- Hardware testing is done by the user; launch via the user's terminal (see memory: testing-the-app).

---

## Phase 1: Mic volume
Status: implemented, compiles; awaiting hardware test
Model: Sonnet 5.5 (small, mirrors existing output-volume code)

- Dial turn scales the default capture device's endpoint volume (same approach as output volume, pointed at the capture device).
- HUD shows mic level; tray icon state for the mode.
- No mute toggle (dropped by decision).

Done when: turning the dial changes the system default mic level, HUD reflects it, and it appears in the Mode Picker.

## Phase 2: Media control (scrub)
Status: implemented, compiles; awaiting hardware test (VLC step sizes unverified)
Model: Sonnet 5.5 (switch to Opus 5.5 if per-app key handling gets fiddly)

- Dial turn scrubs backward/forward in the foreground player. Targets: **YouTube (in browser) and VLC**.
- Implementation: inject seek keystrokes to the foreground window.
  - YouTube: the browser's Windows media session; J/L (10s) if it can't seek. Not Left/Right: those change the volume while YouTube's volume slider has focus.
  - VLC: Left/Right and Shift/Alt/Ctrl variants for short/medium/long jumps. **Verify actual step sizes on the user's VLC version.**
- Detect the foreground app (process name / window title) to choose the key set; fall back to plain Left/Right otherwise.
- Spotify (and any other app with a seekable Windows media session) is seeked through GlobalSystemMediaTransportControls, so it works without focus: 5 s per tick, 10 s when turning fast. Fallback when the session can't seek: Shift+Left/Right to a focused Spotify. Verified on hardware (focused and background).
- Dial press is NOT play/pause (decided: it keeps cycling modes like everywhere else).
- Open questions to settle in-session: seek step size, whether faster turning increases the jump, key repeat/debounce.

Done when: scrubbing works in both YouTube and VLC on hardware.

## Phase 3: Per-app volume
Status: done (hardware-tested 2026-12-18)
Model: Opus 5.5 (Core Audio session/COM edge cases, multiple sessions per process)

- Enumerate audio sessions via `AudioMixer.cs` (likely reuses what ChatMix does).
- **Default target = the foreground app.** Dial turn adjusts that app's session volume.
- HUD shows the app name (and icon if feasible) plus level.
- Handle: foreground app with no audio session (show a message, change nothing), multiple sessions per process, apps that start/stop audio mid-use.
- Optional later: a button to cycle or pin a target app (not in scope for the first pass).

Done when: turning the dial changes only the foreground app's volume, and the HUD names the app.

## Phase 4: Mode switcher selection
Status: done (hardware-tested 2026-12-18)
Model: Sonnet 5.5 (settings UI plus config plumbing)

- Settings: per-mode "include in switcher" checkbox, saved in `AppConfig`.
- The single-button switcher cycles only enabled modes.
- The Mode Picker (hold + turn) still lists every mode (decided: unticking a mode must not shorten the picker).
- Guard: at least one mode must stay enabled.
- Built on the existing `CycleModes` list in `AppConfig` (null = all modes, so future modes join automatically; the Settings window writes null when every mode is ticked and keeps any hand-set order otherwise).
- Saving with the current mode unticked switches to the first enabled mode. The tray's Dial Mode menu still lists every mode.

Done when: toggling modes in Settings changes what the switcher offers (the picker keeps every mode), and the setting persists across restarts.

## Phase 5: Polish and release
Status: done (hardware-tested 2026-12-18); released as v0.0.4 "Lotus"
Model: Haiku 5.5 or Sonnet 5.5 (checklist work, README, release)

- Confirm every mode has a tray icon and HUD theme entry. (All did, but App Volume reused Master's colors; it now has its own `AppAccent` per theme.)
- Full hardware pass on all modes and the switcher.
- Update README, commit, and cut a release (see memory: repo-and-release).

## Phase 6: OBS Volume mode
Status: not started (design saved; no code written yet)
Model: Sonnet 5.5

Dial controls the volume of one OBS audio input through obs-websocket v5 (built into OBS 28+, default `ws://localhost:4455`). No new NuGet package: use `System.Net.WebSockets.ClientWebSocket` and `System.Text.Json`.

Design decisions:
- New `DialMode.Obs` ("OBS Volume"), added at the end of the enum so `CycleModes == null` picks it up automatically.
- New `ObsClient.cs`: minimal v5 client. Hello (op 0) → Identify (op 1, `rpcVersion` 1, `eventSubscriptions` 0). Auth when Hello has `authentication`: `secret = base64(sha256(password + salt))`, `auth = base64(sha256(secret + challenge))`. Requests are op 6 with a `requestId`; responses are op 7, matched through a `ConcurrentDictionary<string, TaskCompletionSource<JsonElement>>`. 3 s connect and request timeouts. Reconnect lazily on the next dial turn.
- New `ObsVolume.cs`: accumulates pending dial deltas (`Interlocked`) and runs one background worker, so fast turns never overlap. The result is posted back to the UI thread for the HUD.
  - Requests: `GetSpecialInputs` (default source = `mic1`, falling back to `desktop1`), `GetInputList` (for the tray menu), `GetInputVolume`, `SetInputVolume` with `inputVolumeMul`.
  - Percent mapping: `percent = cbrt(mul) * 100`, clamped 0-100, and `mul = (percent/100)^3`. Step = `MasterVolumeStep`.
  - Cache the level for about 2 s after our own set, otherwise re-read it so changes made in OBS are respected.
- Config (hand-edited in `config.json` first; Settings UI later if wanted): `ObsHost` ("localhost"), `ObsPort` (4455), `ObsPassword` (""), `ObsInput` (null = default source). The password is stored in plain text in config.json; mention that in the README.
- Wiring, mirroring App Volume:
  - `DialAction.ObsUp/ObsDown`
  - the `KeyboardHook` block (wheel press stays "cycle mode")
  - `OnDialAction` case
  - `AnnounceMode`
  - `UpdateIndicators` (status text and tooltip)
  - `TrayIconRenderer` (level knob like Master/App, fixed soft-blue accent `ObsAccent`)
  - `PickerOrder` needs no change
  - dispose `ObsVolume` in `Shutdown`
- Tray: "OBS Source" submenu built from a cached input list (refreshed on connect and on entering the mode). The first entry is "Default (Mic/Aux)", and picking one calls `UpdateConfigOnDisk`.
- HUD messages: "OBS VOLUME  ·  <input>  ·  NN%"; errors in `AlertAccent` ("OBS isn't running", "Wrong OBS password", "Input not found").

Later ideas (not in scope): OBS scene switching mode, record/stream and mute buttons, a Settings UI group for host/port/password.

Done when: with OBS running (WebSocket server enabled), turning the dial in OBS Volume mode moves the chosen input's fader, the HUD names it, and OBS closed or a wrong password gives a clear HUD message instead of a crash.

## Phase 7: Adobe mode (Photoshop + Lightroom Classic)
Status: proposed, on hold (no code written; the user is checking which software they have, and the job list is not final)

One `Adobe` dial mode that picks its jobs from the foreground app and types that app's keyboard shortcuts. No Adobe plugin.

| App | Job (first = default) | Turning sends (left / right) |
|---|---|---|
| Photoshop | Brush size | `[` / `]` |
| | Brush hardness | `Shift+[` / `Shift+]` |
| | Zoom | `Ctrl+-` / `Ctrl+=` |
| | Undo / redo | `Ctrl+Z` / `Ctrl+Shift+Z` |
| Lightroom Classic | Adjust slider | `-` / `=`, with `Shift` on a fast turn |
| | Choose slider | `,` / `.` |
| | Browse photos | `Left` / `Right` |
| | Star rating | `[` / `]` |

Controls:
- Turn does the current job. A spare side button moves to the next job and the HUD names it; each app remembers its last job.
- Knob press still cycles to the next dial mode.
- With any other app in front, type nothing and say so on the HUD.

To confirm before building:
- Which Lightroom: Classic or the cloud-based one (different shortcuts).
- The job list. Possible swaps: Photoshop layer up/down, brush opacity, pan; Lightroom zoom, pick/reject flag, masking brush size.
- The shortcuts are from memory and untested.

Limits and risks:
- Turning while editing a Photoshop text layer types characters into it.
- Lightroom slider jobs are for the Develop module; in Library, `-` / `=` resize thumbnails.
- Injected `Ctrl+Z` and similar must not trigger the app's own `DialOnly` button bindings, which match injected keys.

Later idea: config-driven app profiles (process name, named jobs, left/right keys), with Adobe as presets, so other apps need no new code.
