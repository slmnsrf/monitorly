/**
 * Pure frame -> number helpers. No hooks anywhere in this file, and no hook is
 * ever called inside a .map or a conditional in this project: the top component
 * reads useCurrentFrame() exactly once and passes `f` down as a plain prop.
 */

export const clamp01 = (x: number) => (x < 0 ? 0 : x > 1 ? 1 : x);

/** progress 0..1 across [delay, delay+over) */
export const t = (f: number, delay: number, over: number) =>
  clamp01((f - delay) / Math.max(1, over));

/** easeOutCubic — general settling */
export const ease = (f: number, delay: number, over: number) => {
  const x = t(f, delay, over);
  return 1 - Math.pow(1 - x, 3);
};

/** easeOutQuint — a hard arrival: type setting, a slab landing */
export const snap = (f: number, delay: number, over: number) => {
  const x = t(f, delay, over);
  return 1 - Math.pow(1 - x, 5);
};

/** easeInOutCubic — sweeps and reveals */
export const inOut = (f: number, delay: number, over: number) => {
  const x = t(f, delay, over);
  return x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2;
};

/** easeInQuart — an accelerating departure */
export const inQ = (f: number, delay: number, over: number) =>
  Math.pow(t(f, delay, over), 4);

/** 0 -> 1 -> 0. Present between `on` and `off`, with fades of `fade` frames. */
export const hold = (f: number, on: number, off: number, fade = 10) =>
  Math.min(ease(f, on, fade), 1 - snap(f, off, fade));

/** linear interpolate */
export const mix = (a: number, b: number, p: number) => a + (b - a) * p;

/** a short decaying spike just after `at` — an impact */
export const spike = (f: number, at: number, over = 14) => {
  const d = f - at;
  if (d < 0 || d > over) return 0;
  return Math.pow(1 - d / over, 2);
};

/** a decaying oscillation, for a slab that lands and settles */
export const settle = (f: number, delay: number, over: number, amp: number) => {
  const x = t(f, delay, over);
  if (x >= 1) return 0;
  return Math.sin(x * Math.PI * 3) * amp * (1 - x) * (1 - x);
};
