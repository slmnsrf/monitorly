# The design, before the code

## The idea in one sentence

The video frame is the monitor: the band's own readouts, blown up into full-frame
typography, spend the first half being buried by windows that are themselves just giant
words in boxes — until a blue line draws across the bottom of the frame, the strip below
it becomes reserved, and everything that maximizes for the rest of the film slams to a
dead stop against it.

No drawn desks, no vector monitors, no illustration standing in for the product. The
1920×1080 frame is the screen the argument happens on, and the typography is made to
suffer — and then be protected by — the exact mechanics the app is about.

## Why the type is what it is

- **Bahnschrift** for display. It is DIN 1451's descendant — road-signage type, the
  typography of reserved space and painted regulation lines, which is literally what the
  film is about: a strip of screen zoned off by the OS. It is also a Windows system face
  for a Windows-native app, variable, with true condensed instances for the colossal
  settings. Segoe was rejected as the default nobody chose; Geist as everyone else's
  dev-tool face.
- **Cascadia Mono** for data. The protagonist of the film is a readout. Its digits tick
  in tabular mono because that is what the audience — people who read sensor numbers —
  trust the shape of.

## Colour carries the argument with the sound off

The film is monochrome — black, greys, off-white — until the turn. The first colour in
it is the blue strikethrough on "a window", which then becomes the AppBar line itself
(#4E9BFA, the icon's own accent). Blue means Monitorly and appears only after the film
stops being about the problem. The band capture brings its own orange sun; that is the
product's colour, not the film's.

The numbers in act one are the numbers in the capture — CPU 50° 10.0%, GPU 51° 7.0%,
21.2 / 32 GB, 32.6° İzmir — so when the real band arrives in the reserved strip, the
viewer has been watching its contents at 100× scale all along.

## Structure — 900 frames, 30.0s @ 30fps

| # | id | s | what happens |
|---|----|---|--------------|
| 1 | readout | 3.0 | Full-frame mono readout, digits ticking. "You put a system monitor on your second screen." |
| 2 | buried | 2.8 | Two word-slabs (email, browser) slide over it; digits tick on in the shrinking sliver, then gone. |
| 3 | pinned | 3.0 | Readout snaps to front, now covering the slab's word. Z-order flickers; both lose. |
| 4 | thesis | 3.0 | WINDOWS / OVERLAP set colossal, the solid word genuinely occluding the outline word. "Overlapping is what a window is for." |
| 5 | turn | 2.4 | "So Monitorly isn't a window." A blue line strikes through "a window" — first colour in the film. |
| 6 | reserve | 3.4 | The same blue line draws full-width near the bottom edge; the real band rises into the strip below it. "A Windows AppBar — the taskbar's own mechanism." |
| 7 | slams | 3.4 | Three windows maximize in rhythm — game, spreadsheet, code — each stopping dead at the line. Thunk, thunk, thunk. |
| 8 | endshere | 2.8 | On the last slab: "Windows now behaves as if the screen ends HERE." — HERE. in blue, planted on the line. Poster frame. |
| 9 | glance | 3.0 | The slab lifts away. Word-roll above the live band: weather, CPU, GPU, memory, disk, network, any JSON API. "Every cell is a small HTML page." |
| 10 | cta | 3.2 | Icon, wordmark, "Not a window.", the GitHub URL. The band never leaves the bottom of the frame. |

The reserved strip is real geometry: from beat 6 to the end, the bottom 150px of the
frame belongs to the band and nothing in the film crosses the line again. The film obeys
the product's rule, which is the whole point.

## Sound

One 31s bed: sparse, dry, tense pulse for the monochrome half; opens into warm confident
motion after the line draws. Effects carry the physics — soft slides for slabs, a dry
flick for the z-order shuffle, a rising sweep with a click for the line drawing, and the
signature: three deep dead-stop slams as the maximized windows hit the band. A quiet
two-note chime under the end card. Everything fires a frame or two before its movement,
because the ear is quicker than the eye.
