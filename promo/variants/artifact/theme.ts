/**
 * artifact — geometry, palette and pure easing helpers.
 *
 * The rule this whole film obeys: BAND is a fixed rectangle of the frame. Nothing that
 * happens after the turn is allowed to enter it, and the band itself never translates,
 * scales or shakes. Every helper here takes `frame` as an argument — none of them are
 * hooks — so they are safe to call inside .map and inside conditionals.
 */

export const FPS = 30;
export const DURATION = 900; // 30.0s

// ---------------------------------------------------------------------------
// Geometry. The video frame is a bezel; the screen lives inside it; the band is
// welded to the inside top edge of the screen.
// ---------------------------------------------------------------------------

export const FRAME = { w: 1920, h: 1080 };

export const SCREEN = { x: 96, y: 60, w: 1728, h: 940 };

// band.png is 1080x160 (6.75:1). Full screen width keeps that ratio exact.
export const BAND = {
  x: SCREEN.x,
  y: SCREEN.y,
  w: SCREEN.w,
  h: Math.round((SCREEN.w * 160) / 1080), // 256
};

// Everything Windows still considers usable once the appbar is registered.
export const WORK = {
  x: SCREEN.x,
  y: BAND.y + BAND.h,
  w: SCREEN.w,
  h: SCREEN.h - BAND.h,
};

/** The bezel plate. A thin matte frame — enough to say "the screen ends here". */
export const BEZEL = { x: 72, y: 36, w: 1776, h: 1000, r: 20 };

// Screen-local coordinates. Everything inside <Screen> is positioned in these.
export const BANDL = { x: 0, y: 0, w: SCREEN.w, h: BAND.h };
export const WORKL = { x: 0, y: BAND.h, w: SCREEN.w, h: SCREEN.h - BAND.h };
export const FULLL = { x: 0, y: 0, w: SCREEN.w, h: SCREEN.h };

// ---------------------------------------------------------------------------
// Palette — sampled straight out of shots/band.png so the film and the product
// are the same colour. Grey is the problem; blue is the product.
// ---------------------------------------------------------------------------

export const C = {
  void: '#05060A', // outside the bezel
  bezel: '#0B0C11',
  bezelEdge: '#1B1E27',
  desk: '#0E1017', // the desktop wallpaper ground

  bandBg: '#121018', // the band's own background
  lavender: '#B99CE8', // the load-bar accent in the band
  sun: '#FF964D', // the weather sun
  weather: '#213749',

  blue: '#58A6FF', // the icon's lit accent strip — "the product"
  blueDim: '#1E4C86',

  // window chrome — deliberately colourless. the problem has no colour.
  win: '#191B21',
  winBar: '#22252D',
  winEdge: '#2E323C',
  winText: '#6E7480',
  winTextDim: '#454A55',

  ink: '#F2F4F8',
  inkDim: '#8A90A0',
  inkFaint: '#4A4F5C',
};

export const FONT = {
  ui: '"Segoe UI Variable Text", "Segoe UI", sans-serif',
  uiDisplay: '"Segoe UI Variable Display", "Segoe UI", sans-serif',
  display: 'Bahnschrift, "DIN Alternate", sans-serif',
  mono: '"Cascadia Mono", Consolas, monospace',
};

// ---------------------------------------------------------------------------
// Pure easing. No hooks — call these anywhere, any number of times.
// ---------------------------------------------------------------------------

export const clamp = (v: number, lo = 0, hi = 1) => Math.min(hi, Math.max(lo, v));

/** Linear 0→1 across `over` frames beginning at `delay`. */
export const lin = (frame: number, delay: number, over: number) =>
  over <= 0 ? (frame >= delay ? 1 : 0) : clamp((frame - delay) / over);

/** Smooth 0→1. The default curve for anything that is not a collision. */
export const ease = (frame: number, delay: number, over: number) => {
  const t = lin(frame, delay, over);
  return t * t * (3 - 2 * t);
};

/** Fast out, slow in — for arrivals that should feel driven. */
export const easeOut = (frame: number, delay: number, over: number) => {
  const t = lin(frame, delay, over);
  return 1 - Math.pow(1 - t, 3);
};

/** Slow start, hard finish — for a window being thrown at the boundary. */
export const easeIn = (frame: number, delay: number, over: number) => {
  const t = lin(frame, delay, over);
  return t * t * t;
};

/** Accelerate then arrive dead — the motion of something that hits a wall. */
export const slam = (frame: number, delay: number, over: number) => {
  const t = lin(frame, delay, over);
  return Math.pow(t, 2.2);
};

/** 0→1→0 window. Useful for flashes and cards that come and go. */
export const pulse = (frame: number, delay: number, up: number, hold: number, down: number) =>
  ease(frame, delay, up) * (1 - ease(frame, delay + up + hold, down));

/** Decaying oscillation for impact shake. Applied to the world, never the band. */
export const shake = (frame: number, at: number, amp: number, decay = 9) => {
  const t = frame - at;
  if (t < 0 || t > decay * 4) return 0;
  return Math.sin(t * 1.5) * amp * Math.exp(-t / decay);
};

export const mix = (a: number, b: number, t: number) => a + (b - a) * clamp(t);

/** True for `len` frames starting at `at`. */
export const between = (frame: number, at: number, len: number) =>
  frame >= at && frame < at + len;
