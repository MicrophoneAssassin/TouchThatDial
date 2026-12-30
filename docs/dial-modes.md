# Dial modes

[Back to the README](../README.md)

The dial is in **ChatMix** while you're in a Discord voice chat and in **Master Volume** otherwise, and moves between the
two when you join or leave. It can tell because Discord is using a microphone, so listening in without one doesn't count.
If you've switched to any other mode, it stays there.

| Mode              | Turning the dial…                                                         | Tray knob |
|-------------------|---------------------------------------------------------------------------|-----------|
| **ChatMix**       | Left moves the balance toward **Game** (Chat gets quieter), right toward **Chat** (Game gets quieter) | Pointer shows the balance, in the Game or Chat color |
| **Master Volume** | Changes Windows volume, as if the app weren't running (see `MasterVolumeMethod`). If Windows doesn't respond, e.g. right after signing in, the app changes it itself | Master color (green in Dark), pointer follows the level |
| **Mic Volume**    | Changes the default microphone's level                                    | Chat color, pointer follows the level |
| **Media Scrub**   | Seeks back / forward in the current player ([below](#media-scrub))                        | Game color |
| **App Volume**    | Changes only the foreground app's volume (its slider in the Windows Volume Mixer). The HUD names the app, or says so if it isn't playing audio | App color (amber in Dark), pointer follows the level |
| **Audio Output**  | Lists your speakers, headphones and other outputs on the HUD, starting at the current one; turning steps through them. Windows switches when you stop turning for a moment, and the dial goes back to the mode it was in before | Two pointers, like a selector switch |
| **GrooveBox**     | Works the squelch pad in Four on the Floor, a separate groovebox app: right opens the filter, left closes it, 5% per detent. Pressing the knob or the top middle button switches the dial between filter and squelch. Off by default ([below](#groovebox)) | Blue, a low-pass curve instead of a pointer |
| **Statsquatch**   | Steps the second panel of the Statsquatch strip, a separate app, through its screens: right for the next, left for the previous. Off by default ([below](#statsquatch)) | App color, three bars instead of a pointer |

## ChatMix curve

The curve is the one Arctis headsets use: at the center both sides are at 100%; moving the dial only
ever *lowers* the other side (`-30` → Game 100% / Chat 70%).

## Audio Output

**Audio Output** changes the Windows default output device. If you use a separate *default communications
device* for voice chat, that one stays as it is; otherwise it moves along. Apps set to a specific output
in their own settings or in Windows' Volume Mixer don't move.

## GrooveBox

**GrooveBox** types `+` or `-` (filter), or `'` or `;` (squelch), into Four on the Floor, and only while that is the window in front. Otherwise it
types nothing and the HUD says so. The knob press and the Mode Picker leave this mode out until you tick it in
**Settings… → Dial modes**; **Dial Mode** in the tray menu always has it.

In this mode, with Four on the Floor in front, the D100H's three top buttons work it too: previous pattern, switch
between filter and squelch, and next pattern. So do the media keys on a keyboard. Otherwise they all stay normal media keys. A top button you've
assigned to something else keeps that job.

Pressing the knob there also switches between filter and squelch instead of cycling modes. To leave the mode, use the Mode
Picker or the tray menu, or press the knob with another window in front. If you left Mute to Windows, the knob press still mutes.

## Statsquatch

**Statsquatch** works whichever window is in front. The HUD says so if the strip is closed, hidden behind a full-screen
window, or too narrow for a second panel. Like GrooveBox, the knob press and the Mode Picker leave it out until you
tick it in **Settings… → Dial modes**.

## Media Scrub

**Media Scrub** picks how to seek from the foreground app:

- **Browsers** (YouTube): seeks through the browser's Windows media session, 5 s per detent, 10 s when you
  turn quickly. If the browser doesn't offer that, it sends J / L (10 s), which YouTube understands.
- **VLC**: Shift + Left / Right (short jump), Alt + Left / Right (medium jump) when you turn quickly.
- **Anything else**, e.g. Spotify: seeks through the Windows media session (the one the volume
  flyout shows), so it works without focus: 5 s per detent, 10 s when you turn quickly. If nothing there can seek,
  Spotify in front gets Shift + Left / Right and other apps get Left / Right.

## Knob press and mode switching

By default, pressing the knob cycles to the next mode, so it can get you back to ChatMix ([GrooveBox](#groovebox) is the exception).
In **Media Scrub** it goes to Master Volume instead, and the next press goes back to scrubbing, so you can change the
volume of what you're watching. Use the Mode Picker, a **Cycle Dial Mode** button or the tray menu to pick another mode.
If neither of those buttons is assigned, the knob press cycles modes there too.

Which modes the knob press and **Cycle Dial Mode** buttons step through, and which ones the Mode Picker lists, is set
in **Settings… → Dial modes**; **Dial Mode** in the tray menu always lists every mode. To reset the balance to
center, use **Reset to Center** in the tray menu or assign the **Reset to Center** action to a dial
button. Set `"WheelPress": "ResetBalance"` to get the old behaviour back: the knob press resets to center
in ChatMix and mutes in Master Volume. `"PassThrough"` leaves Mute to Windows in every mode. You can also pick
these in **Settings… → Dial modes**.

## Master Volume method

- **PassThrough** (default): in Master Volume mode the keys go to Windows unchanged, so the normal
  volume flyout appears. If Windows doesn't act on them, the app changes the volume without showing its HUD.
- **Direct**: the app changes the default device's master volume and shows it in its own HUD,
  with your theme.

You can also choose this in **Settings… → Dial modes → Master Volume display**.

Shift + turn no longer controls master volume by default. Set `ShiftForMasterVolume` to `true` to
turn it back on alongside the buttons.
