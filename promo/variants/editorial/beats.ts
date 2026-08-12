/** Every beat boundary in one table, in frames at 30fps. */
export const BEAT = {
  set: { in: 0, out: 130 }, //  0.00 – 4.33  paper, rules, the headline sets
  flow: { in: 130, out: 235 }, //  4.33 – 7.83  deck, byline, the columns flow
  buried: { in: 235, out: 355 }, //  7.83 – 11.83 the monitor, then slabs at 272/300/328
  pinned: { in: 355, out: 412 }, // 11.83 – 13.73 pinned on top, in the way
  clear: { in: 412, out: 462 }, // 13.73 – 15.40 swept off, the page bare
  quote: { in: 462, out: 558 }, // 15.40 – 18.60 the pull quote across the gutter
  folio: { in: 558, out: 712 }, // 18.60 – 23.73 lift at 598, rule at 616, plate at 640
  proof: { in: 712, out: 796 }, // 23.73 – 26.53 maximizations at 712/736/758, dead stop
  end: { in: 796, out: 900 }, // 26.53 – 30.00 the finished spread
} as const;

/** Sound cues. Every one fires 2–4 frames before the movement it belongs to. */
export const CUES: Array<{ at: number; file: string; vol: number }> = [
  { at: 4, file: 'press.mp3', vol: 0.36 }, // the sheet lands
  { at: 42, file: 'press.mp3', vol: 0.42 }, // headline line 1 sets
  { at: 70, file: 'press.mp3', vol: 0.42 }, // headline line 2 sets
  { at: 128, file: 'sweep.mp3', vol: 0.22 }, // the columns flow

  { at: 270, file: 'slap.mp3', vol: 0.6 }, // slab 1 — the columns go
  { at: 298, file: 'slap.mp3', vol: 0.66 }, // slab 2 — the monitor goes
  { at: 326, file: 'slap.mp3', vol: 0.72 }, // slab 3 — the headline goes
  { at: 352, file: 'press.mp3', vol: 0.55 }, // pinned to the front

  { at: 410, file: 'sweep.mp3', vol: 0.5 }, // everything swept off

  { at: 614, file: 'rule.mp3', vol: 0.62 }, // the folio rule is drawn
  { at: 638, file: 'press.mp3', vol: 0.5 }, // the plate is tipped in

  { at: 713, file: 'stop.mp3', vol: 0.58 }, // maximized — dead stop at the rule
  { at: 737, file: 'stop.mp3', vol: 0.62 },
  { at: 759, file: 'stop.mp3', vol: 0.66 },
  { at: 774, file: 'sweep.mp3', vol: 0.4 }, // and away

  { at: 796, file: 'press.mp3', vol: 0.34 }, // the sign-off sets
];
