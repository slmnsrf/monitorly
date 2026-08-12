// The whole film lives on one character ruler. 1920 = 80 columns of 24px.
// 1080 = 27 rows of 40px. Every size in the film is an integer multiple of a cell,
// so nothing is ever off-grid — that is the entire typographic system.

export const CW = 24; // cell width
export const CH = 40; // cell height
export const COLS = 80;
export const ROWS = 27;

export const x = (col: number) => col * CW;
export const y = (row: number) => row * CH;

// Type scale. s=1 -> 40px type on a 24x40 cell. s=2 -> 80px on 48x80. s=4 -> 160px on 96x160.
// An XL character is exactly one 4x4 block of cells.
export const size = (s: number) => 40 * s;

export const MONO = '"Cascadia Mono", Consolas, monospace';

export const C = {
  bg: '#07090c',
  text: '#ced5de',
  mid: '#6b7684',
  dim: '#39424e',
  faint: '#1b212a',
  rule: '#4d9dff', // reserved for the band and its boundary. Nothing else is ever blue.
  ruleDim: '#1e3a5f',
  warm: '#ff9147',
  // Windows must sit clearly above the ground, or a screen full of them reads as an
  // empty screen rather than as a screen that has been taken.
  win: ['#1c232d', '#161c25', '#212933', '#131922', '#1f2731', '#191f28'],
  winEdge: '#39434f',
  winText: '#2b333e',
};

// ---- pure timing helpers. Never a hook, so the call count can never change. ----

const clamp01 = (v: number) => (v < 0 ? 0 : v > 1 ? 1 : v);

/** 0 before `delay`, 1 after `delay+over`, smooth between. */
export const ease = (frame: number, delay: number, over: number) => {
  const t = clamp01((frame - delay) / Math.max(1, over));
  return t * t * (3 - 2 * t);
};

/** Fast out, hard landing — the motion of a window snapping into place. */
export const snap = (frame: number, delay: number, over: number) => {
  const t = clamp01((frame - delay) / Math.max(1, over));
  return 1 - Math.pow(1 - t, 4);
};

export const lin = (frame: number, delay: number, over: number) =>
  clamp01((frame - delay) / Math.max(1, over));

/** Linear ramp up then down, for flashes. */
export const pulse = (frame: number, at: number, up: number, down: number) => {
  if (frame < at) return 0;
  if (frame < at + up) return (frame - at) / up;
  return clamp01(1 - (frame - at - up) / down);
};

/** Whole-cell quantisation: a wipe edge must always land on a character boundary. */
export const cells = (v: number) => Math.round(v);
