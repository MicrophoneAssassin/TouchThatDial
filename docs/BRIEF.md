# TouchThatDial

Project brief, as of 2026-12-31.

Turn a media-key volume knob (Ulanzi D100H) into an Arctis-style Game/Chat ChatMix crossfader on Windows 11.

**Repo:** https://github.com/MicrophoneAssassin/TouchThatDial (public)
**Stack:** C#
**Latest release:** 0.1.9 "Juglans" (2026-12-27)

**Progress (2026-12-27)**
0.1.9 "Juglans": the Walnut theme's wooden end cheeks have realistic grain.

0.1.8 "Larry":
- The dial defaults to ChatMix only while you're in a Discord voice chat, and to Master Volume otherwise
- In Media Scrub, pressing the knob switches to Master Volume and back
- After picking an audio output, the dial returns to the mode it was in

After 0.1.9, pushed but not released: much cheaper audio polling and fixes for causes of a dead dial.

0.1.7 "Phuture" (2026-12-26):
- Walnut theme: a black faceplate between wooden end cheeks
- In GrooveBox mode, pressing the knob switches between filter and squelch
- Fixed the dial sometimes doing nothing right after signing in

0.1.6 "Tong" (2026-12-25):
- The dial's top buttons work in GrooveBox mode
- Softer Discord message sounds while you're in another app (off by default)
- GrooveBox mode recognizes the installed Four on the Floor

0.1.5 "Moroder" (2026-12-25):
- Statsquatch mode (below)
- The Ulanzi D100H preset sets up a Spotify / YouTube volume button

The repo has a gallery of themes, fonts, modes and settings, and a D100H quickstart page.

**GrooveBox dial mode**
The dial works the filter and squelch in Four on the Floor. Press the knob or the middle top button to switch between them; the outer two top buttons change the pattern. It only works while Four on the Floor is in front. Off by default; turn it on in Settings → Dial modes.

**Statsquatch mode, or "Squatch mode"** (released in 0.1.5)
Makes the dial an accessory for Statsquatch. Turning it changes what the second panel of the desktop strip shows: right for the next screen, left for the previous. It works whichever window is in front, and the on-screen display says so if there's no second panel to turn. Off by default.

Maybe someday, not built:
- **Press the knob:** same as tapping the middle of the screen: poke Squatch, change the graph count, or switch between two games. For now a press still switches modes.
- **"Auto" as a stop** when turning, to go back to following what's going on.

Staying as they are:
- **Mode Picker button:** how you get in and out of the mode.
- **Spotify / YouTube button:** always on. Click it and the dial changes that volume; click again to go back.
- **Left side buttons:** not needed, since they're hard to reach.

Suggested details:
- If no Mode Picker button is assigned, pressing the knob keeps switching modes, so nobody gets stuck in Statsquatch mode.
- No hold actions: the D100H's side buttons only send instant taps.
- A poke can depend on his costume: in Dune he sips from his stillsuit.
- In other modes he can still react: he covers his ears when the volume goes up, or leans toward Game or Chat as you mix.

**On hold: Adobe mode**
A dial mode for Photoshop (brush size, hardness, zoom, undo) and Lightroom Classic (sliders, browsing, star ratings) that types their keyboard shortcuts. Proposed in PLAN.md, no code written. Waiting on which Adobe software is in use and the final job list.

**Next step**
Nothing planned right now. Pressing the knob to poke Squatch is a maybe someday (2026-12-26).
