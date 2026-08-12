// Where everything lives in the falling column. World px; y grows downward.
// The camera curve in camera.ts is written against these numbers, so moving one means
// moving the other.

export const Y = {
  caption: -430, // "a system monitor on your second screen"
  readout: 60, // the panel, centre
  buries: 1180, // "the first window you open buries it"
  pinned: 2260, // "in the way of everything"
  thesis: 4300, // WINDOWS / OVERLAP, colossal
  turn: 6100, // "so Monitorly is not a window" — first colour
  ladderTop: 6560, // the rungs that whip past during the plunge
  floor: 9200, // the line — handed to screen space at DOCK

  // after the dock. The line is pinned; the column keeps sliding up behind it.
  appbar: 8760,
  /** DOCK_Y + 1440 - 370: the settle puts the whole card between the top of the frame
   *  and the line, with nothing crossing it. */
  card: 9984,
};

/** half-width of the readable column at z = 1 */
export const COL = 820;
