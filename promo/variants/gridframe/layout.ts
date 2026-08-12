// ---------------------------------------------------------------------------
// The frame, divided. Every number in the film comes from here.
// ---------------------------------------------------------------------------

export const FPS = 30;
export const DURATION = 900; // 30.0s

export const FRAME_W = 1920;
export const FRAME_H = 1080;

/** The instrument column. Every word the film says lives inside it. */
export const COL_X = 0;
export const COL_W = 480;

/** The screen. No word of the film's is ever permitted inside it. */
export const SCR_X = 480;
export const SCR_Y = 0;
export const SCR_W = 1440;
export const SCR_H = 1080;

/** band.png is 1080x160 -> 6.75:1. Every band rect keeps that ratio exactly. */
export const BAND_RATIO = 1080 / 160;

/** The reserved strip, once claimed: the full width of the screen, flush to its top edge. */
export const STRUT_H = Math.round(SCR_W / BAND_RATIO); // 213
export const STRUT_LINE = SCR_Y + STRUT_H;

/** What is left for everything else, afterwards. */
export const WORK_Y = STRUT_LINE;
export const WORK_H = SCR_H - STRUT_H; // 867

export type Rect = { x: number; y: number; w: number; h: number };

export const rect = (x: number, y: number, w: number, h: number): Rect => ({ x, y, w, h });

/** A rect in screen-space, i.e. relative to the screen region's own origin. */
export const scr = (x: number, y: number, w: number, h: number): Rect =>
  rect(SCR_X + x, SCR_Y + y, w, h);

// --- palette ---------------------------------------------------------------
export const C = {
  black: '#000000',
  colBg: '#07080A',
  scrBg: '#101319',
  rule: '#1D212A',
  ruleLit: '#333A47',

  paneBg: '#191E26',
  paneBg2: '#1F252F',
  paneBg3: '#262D39',
  paneEdge: '#333B49',
  paneChrome: '#2A313D',
  paneLine: '#3A4353',

  text: '#DDE2E9',
  dim: '#79808D',
  faint: '#4A515D',
  ghost: '#5C6573',

  blue: '#4E9BFA',
  blueDim: '#2F6DBE',
} as const;

export const MONO = "'Cascadia Mono', Consolas, monospace";

// --- easing ----------------------------------------------------------------
// Pure helpers. Never a hook inside a loop.

export const clamp01 = (t: number) => (t < 0 ? 0 : t > 1 ? 1 : t);

/** Window-manager snap: fast out of the gate, dead stop at the end. */
export const snapEase = (t: number) => 1 - Math.pow(1 - clamp01(t), 4);

/** Softer, for things that drift rather than snap. */
export const softEase = (t: number) => {
  const x = clamp01(t);
  return x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2;
};

/** Progress of `frame` through a window that starts at `delay` and lasts `over`. */
export const ease = (frame: number, delay: number, over: number, fn = snapEase) =>
  fn(clamp01((frame - delay) / over));

export const lerp = (a: number, b: number, t: number) => a + (b - a) * t;

export const lerpRect = (a: Rect, b: Rect, t: number): Rect => ({
  x: lerp(a.x, b.x, t),
  y: lerp(a.y, b.y, t),
  w: lerp(a.w, b.w, t),
  h: lerp(a.h, b.h, t),
});

/** 1 inside [a,b), fading in over `fi` and out over `fo`. */
export const hold = (frame: number, a: number, b: number, fi = 6, fo = 6) =>
  Math.min(ease(frame, a, fi, softEase), 1 - ease(frame, b, fo, softEase));
