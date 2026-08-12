import { DOCK, FLOOR, LINE_Y } from './theme';

// One camera, 900 frames, never cut. Everything the viewer sees is this function.
//
// The rule of the curve: it rests where the argument needs reading and sprints where it
// does not, and at frame DOCK it hits the line and stops — a real stop, with a recoil,
// not a decelerating ease. After that it only ever drifts.

type Ease = 'lin' | 'in' | 'out' | 'io' | 'soft' | 'slam';

const EASE: Record<Ease, (t: number) => number> = {
  lin: (t) => t,
  in: (t) => t * t * t,
  out: (t) => 1 - Math.pow(1 - t, 3),
  io: (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2),
  soft: (t) => t * t * (3 - 2 * t),
  // gathers speed all the way in and arrives at full tilt — the fall onto the line
  slam: (t) => Math.pow(t, 2.1),
};

type Key = { f: number; y: number; z: number; x?: number; e?: Ease };

/** camera y at the dock: puts world FLOOR at screen LINE_Y with z = 1 */
export const DOCK_Y = FLOOR - (LINE_Y - 540);

const KEYS: Key[] = [
  // 0.0  a temperature, too close to read as anything but shape
  { f: 0, y: 14, z: 2.95, e: 'lin' },
  { f: 30, y: 74, z: 2.1, e: 'out' },
  // 3.2  pulls back off the digit: the whole readout, small, alone on a grey field
  { f: 96, y: 130, z: 0.72, e: 'io' },
  // 4.4  nearly at rest while the first window slides across it
  { f: 132, y: 196, z: 0.7, e: 'lin' },
  // 7.0  falls away from the wreck of it
  { f: 210, y: 1180, z: 0.86, e: 'io' },
  // 9.4  pinned on top, and in the way of everything
  { f: 282, y: 2260, z: 0.86, e: 'soft' },
  { f: 318, y: 2470, z: 0.84, e: 'lin' },
  // 13.6 pulls right back: the thesis, colossal, near rest
  { f: 408, y: 4200, z: 0.335, e: 'io' },
  { f: 430, y: 4380, z: 0.35, e: 'lin' },
  // 15.8 back in close for the turn, and almost stops to say it
  { f: 474, y: 6100, z: 0.8, e: 'io' },
  { f: 506, y: 6250, z: 0.82, e: 'lin' },
  // 17.6 lets go. Gathers for three quarters of a second, then falls flat out for
  // another second and a half so the line has time to come up at you.
  { f: 528, y: 6900, z: 0.87, e: 'in' },
  { f: DOCK, y: DOCK_Y, z: 1, e: 'lin' },
  // rest on the line. the fall is over and it was stopped, not eased.
  { f: 608, y: DOCK_Y, z: 1, e: 'lin' },
  // 20.3 onward: a drift, never a fall again. It covers ground while the windows are in
  // the way, so that when they lift the answer is already sitting there.
  { f: 660, y: DOCK_Y + 250, z: 1, e: 'soft' },
  { f: 720, y: DOCK_Y + 560, z: 1, e: 'lin' },
  { f: 786, y: DOCK_Y + 900, z: 1, e: 'lin' },
  { f: 834, y: DOCK_Y + 1240, z: 1, e: 'lin' },
  // settles, and keeps a residue of movement that never quite reaches zero
  { f: 878, y: DOCK_Y + 1424, z: 1, e: 'out' },
  { f: 900, y: DOCK_Y + 1440, z: 1, e: 'lin' },
];

const at = (f: number, pick: (k: Key) => number) => {
  if (f <= KEYS[0].f) return pick(KEYS[0]);
  const last = KEYS[KEYS.length - 1];
  if (f >= last.f) return pick(last);
  for (let i = 0; i < KEYS.length - 1; i++) {
    const a = KEYS[i];
    const b = KEYS[i + 1];
    if (f >= a.f && f <= b.f) {
      const t = (f - a.f) / (b.f - a.f);
      const e = EASE[b.e ?? 'io'](t);
      return pick(a) + (pick(b) - pick(a)) * e;
    }
  }
  return pick(last);
};

/** Damped impact. Shakes the whole frame, band included — the view took the hit. */
const impulse = (f: number, at0: number, amp: number, len: number) => {
  if (f < at0 || f > at0 + len) return 0;
  const t = (f - at0) / len;
  return Math.sin(t * Math.PI * 3) * amp * Math.pow(1 - t, 2.4);
};

/** Screen-space shake, applied outside the camera so nothing is exempt from it. */
export const shake = (f: number) => {
  return (
    impulse(f, DOCK, 19, 17) + // the camera hits the line
    impulse(f, 658, 7, 11) + // three windows maximize and stop on it
    impulse(f, 708, 7, 11) +
    impulse(f, 758, 9, 12)
  );
};

export type Cam = { x: number; y: number; z: number };

export const cam = (f: number): Cam => ({
  x: at(f, (k) => k.x ?? 0),
  y: at(f, (k) => k.y),
  z: at(f, (k) => k.z),
});

/** world -> screen transform for the falling column */
export const camTransform = (c: Cam) =>
  `translate(${960 - c.x * c.z}px, ${540 - c.y * c.z}px) scale(${c.z})`;

/** Downward speed in screen px per frame — used for speed-cued detail, not for layout. */
export const speed = (f: number) => {
  const a = cam(Math.max(0, f - 1));
  const b = cam(f);
  return (b.y - a.y) * b.z;
};
