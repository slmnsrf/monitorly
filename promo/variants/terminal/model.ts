import { snap } from './grid';

// ---------------------------------------------------------------------------
// The reserved strip. 4 rows of 40px = 160px, which is the real band's height.
// ---------------------------------------------------------------------------
export const RESERVE_TOP = 23;
export const SCREEN_BOTTOM = 27;
/** Rows 0-2 are the film's own status bar. No window is ever laid into them. */
export const CHROME_ROWS = 3;

// ---------------------------------------------------------------------------
// Windows.
//
// Every window runs from its top row down to the bottom of the WORK AREA — which
// is the whole point of the film. The only difference between the burial in beat 2
// and the stop in beat 5 is the value of `workBottom`, because that is the only
// difference SHAppBarMessage actually makes. Same function, same easing, same
// stagger, one number.
// ---------------------------------------------------------------------------
export type WinDef = {
  col: number;
  row: number;
  w: number;
  at: number; // frames after the flood's base
  tint: number;
  label: string;
};

export const FLOOD: WinDef[] = [
  { col: 0, row: 5, w: 53, at: 0, tint: 0, label: 'chrome' },
  { col: 19, row: 3, w: 49, at: 27, tint: 2, label: 'code' },
  { col: 33, row: 10, w: 47, at: 54, tint: 4, label: 'slack' },
];

export const PILE: WinDef[] = [
  { col: 0, row: 3, w: 80, at: 0, tint: 1, label: 'maximised' },
  { col: 6, row: 6, w: 40, at: 26, tint: 3, label: 'explorer' },
  { col: 30, row: 8, w: 50, at: 40, tint: 5, label: 'teams' },
  { col: 12, row: 4, w: 62, at: 54, tint: 2, label: 'photoshop' },
  { col: 40, row: 7, w: 40, at: 66, tint: 4, label: 'spotify' },
];

export const WIN_DUR = 8;
export const ROW_STAGGER = 0.34;

export type WinState = { def: WinDef; rows: { r: number; n: number }[] };

/** How far each row of a window has arrived, clipped to the work area. */
export const winState = (
  def: WinDef,
  frame: number,
  base: number,
  workBottom: number,
  retract = 1
): WinState => {
  const rows: { r: number; n: number }[] = [];
  const bottom = Math.min(SCREEN_BOTTOM, workBottom);
  for (let r = def.row; r < bottom; r++) {
    const p = snap(frame, base + def.at + (r - def.row) * ROW_STAGGER, WIN_DUR);
    const n = Math.round(p * def.w * retract);
    if (n > 0) rows.push({ r, n });
  }
  return { def, rows };
};

/**
 * The frame at which each window's LAST row finishes arriving — i.e. the moment it
 * hits the floor. Drives both the flash on the rule and the sound cues, so the
 * picture and the clack can never drift apart.
 */
export const landings = (defs: WinDef[], base: number, workBottom: number) =>
  defs.map((d) => base + d.at + (Math.min(SCREEN_BOTTOM, workBottom) - 1 - d.row) * ROW_STAGGER + WIN_DUR);

export const floodAt = (
  defs: WinDef[],
  frame: number,
  base: number,
  workBottom: number,
  retract = 1
): WinState[] => defs.map((d) => winState(d, frame, base, workBottom, retract));

/** Is this cell buried under any window? */
export const isCovered = (col: number, row: number, wins: WinState[]) => {
  for (const w of wins) {
    for (const rr of w.rows) {
      if (rr.r === row && col >= w.def.col && col < w.def.col + rr.n) return true;
    }
  }
  return false;
};

/** Topmost window at a cell, for drawing that window's own content. */
export const topAt = (col: number, row: number, wins: WinState[]): WinState | null => {
  let top: WinState | null = null;
  for (const w of wins) {
    for (const rr of w.rows) {
      if (rr.r === row && col >= w.def.col && col < w.def.col + rr.n) top = w;
    }
  }
  return top;
};

// ---------------------------------------------------------------------------
// The readout: the real band, transcribed onto the ruler. The values tick at 4 Hz
// the way the real ones do, in tabular figures, so no column ever moves.
// ---------------------------------------------------------------------------
const wob = (t: number, seed: number) =>
  Math.sin(t * 0.9 + seed * 7.3) * 0.6 + Math.sin(t * 0.31 + seed * 3.1) * 0.4;

const pad = (s: string, n: number) => (s.length >= n ? s : ' '.repeat(n - s.length) + s);

export type Piece = {
  col: number;
  row: number;
  s: number;
  text: string;
  tone: 'label' | 'value' | 'sub' | 'warm';
};

export const readout = (frame: number): Piece[] => {
  const t = Math.floor(frame / 7); // sensors refresh, they do not stream
  const cpuL = 10.0 + wob(t, 1) * 3.4;
  const cpuC = 4.32 + wob(t, 2) * 0.07;
  const gpuL = 7.0 + wob(t, 3) * 2.1;
  const gpuC = 1860 + Math.round(wob(t, 4) * 34);
  const mem = 21.2 + wob(t, 5) * 0.22;
  const cpuT = 50 + Math.round(wob(t, 6) * 0.7);
  const gpuT = 51 + Math.round(wob(t, 7) * 0.7);

  return [
    { col: 2, row: 23, s: 1, text: 'İZMİR', tone: 'label' },
    { col: 22, row: 23, s: 1, text: 'CPU', tone: 'label' },
    { col: 40, row: 23, s: 1, text: 'GPU', tone: 'label' },
    { col: 58, row: 23, s: 1, text: 'MEM', tone: 'label' },
    { col: 68, row: 23, s: 1, text: 'NET', tone: 'label' },

    { col: 2, row: 24, s: 2, text: '32.6°', tone: 'warm' },
    { col: 22, row: 24, s: 2, text: `${cpuT}°`, tone: 'value' },
    { col: 40, row: 24, s: 2, text: `${gpuT}°`, tone: 'value' },
    { col: 58, row: 24, s: 2, text: pad(mem.toFixed(1), 4), tone: 'value' },

    { col: 2, row: 26, s: 1, text: 'MAINLY CLEAR', tone: 'sub' },
    { col: 22, row: 26, s: 1, text: `${pad(cpuL.toFixed(1), 4)}%  ${cpuC.toFixed(2)} GHZ`, tone: 'sub' },
    { col: 40, row: 26, s: 1, text: `${pad(gpuL.toFixed(1), 4)}%  ${gpuC.toLocaleString('en-US')} MHZ`, tone: 'sub' },
    { col: 58, row: 26, s: 1, text: 'OF 32 GB', tone: 'sub' },
  ];
};

/** The sparkline in the last cell — the band's ambient animation, on the ruler. */
const BARS = '▁▂▃▄▅▆▇█';
export const netBars = (frame: number, n: number) => {
  let s = '';
  for (let i = 0; i < n; i++) {
    const t = Math.floor(frame / 4) - (n - i);
    const v = (Math.sin(t * 0.7 + i * 0.3) * 0.5 + Math.sin(t * 0.23 + 2) * 0.5 + 1) / 2;
    s += BARS[Math.max(0, Math.min(7, Math.floor(v * 7.99)))];
  }
  return s;
};

/**
 * How many characters of the readout you can actually read. This is the film's
 * argument reduced to one integer, so it is counted honestly rather than scripted.
 */
// Counted against a canonical layout, so the denominator can never flicker when a
// ticking value crosses ten and gains a digit. The columns are fixed; only the
// glyphs in them change.
const CANON: Piece[] = [
  ...readout(0),
  { col: 68, row: 24, s: 2, text: netBars(0, 5), tone: 'value' },
];

export const READOUT_TOTAL = CANON.reduce(
  (n, p) => n + p.text.split('').filter((ch) => ch !== ' ').length,
  0
);

export const visibleChars = (wins: WinState[]) => {
  let seen = 0;
  for (const p of CANON) {
    for (let i = 0; i < p.text.length; i++) {
      if (p.text[i] === ' ') continue;
      const c = p.col + i * p.s;
      if (!isCovered(c, p.row, wins) && !isCovered(c, p.row + p.s - 1, wins)) seen++;
    }
  }
  return { seen, total: READOUT_TOTAL };
};

// ---------------------------------------------------------------------------
// Window contents. Dim, but real words — so that four rows of it going missing
// reads as a loss rather than as a texture change.
// ---------------------------------------------------------------------------
const POOL =
  'render commit branch build target config module import export return client server request handler value index cache route schema render layout buffer stream socket worker thread queue signal parse token frame paint measure layout invalidate resolve pending accept reject'.split(
    ' '
  );

export const docLine = (seed: number, cols: number) => {
  let s = '';
  let k = seed * 2654435761;
  const next = () => {
    k = (k * 1103515245 + 12345) & 0x7fffffff;
    return k / 0x7fffffff;
  };
  const indent = Math.floor(next() * 4) * 2;
  s += ' '.repeat(indent);
  while (s.length < cols) {
    const w = POOL[Math.floor(next() * POOL.length)];
    if (s.length + w.length > cols) break;
    s += w + (next() > 0.86 ? '. ' : ' ');
  }
  return s.slice(0, cols);
};
