// ---------------------------------------------------------------------------
// The layout engine's whole session, as data. Screen-local coordinates:
// (0,0) is the top-left of the screen region, 1440 x 1080.
// ---------------------------------------------------------------------------

import { Rect, SCR_H, SCR_W, STRUT_H, WORK_H, WORK_Y } from './layout';

const L = (x: number, y: number, w: number, h: number): Rect => ({ x, y, w, h });

export type Key = { at: number; dur: number; r: Rect };
export type PaneKind = 'doc' | 'grid' | 'solid' | 'band' | 'card';

export type Pane = {
  id: string;
  kind: PaneKind;
  seed: number;
  /** first visible frame */
  from: number;
  /** last visible frame, exclusive */
  to: number;
  z: number;
  zKeys?: { at: number; z: number }[];
  keys: Key[];
  /** draw a dashed snap preview in the 7 frames before `from` */
  ghost?: boolean;
  /** content offset, for lines running behind an obstruction */
  scroll?: { a: number; b: number; from: number; to: number };
  tint?: number;
};

// --- the tilings the engine solves for -------------------------------------
const FULL = L(0, 0, SCR_W, SCR_H);

// four panes over the whole screen, before the strip is reserved
const Q1 = L(0, 0, 715, 535);
const Q2 = L(725, 0, 715, 535);
const Q3 = L(0, 545, 715, 535);
const Q4 = L(725, 545, 715, 535);

// the same four, re-solved for a work area that is 213px shorter
const R1 = L(0, WORK_Y, 715, 428);
const R2 = L(725, WORK_Y, 715, 428);
const R3 = L(0, WORK_Y + 438, 715, 429);
const R4 = L(725, WORK_Y + 438, 715, 429);

export const MAXW = L(0, WORK_Y, SCR_W, WORK_H);
const HALF_L = L(0, WORK_Y, 715, WORK_H);
const HALF_R = L(725, WORK_Y, 715, WORK_H);
const TH1 = L(0, WORK_Y, 473, WORK_H);
const TH2 = L(483, WORK_Y, 473, WORK_H);
const TH3 = L(966, WORK_Y, 474, WORK_H);
const ROW_T = L(0, WORK_Y, SCR_W, 428);
const ROW_B = L(0, WORK_Y + 438, SCR_W, 429);

// the band, in its two regimes: a floating window, then the reserved strip
export const BAND_FLOAT = L(60, 64, 1200, 204); // 26px chrome + 178px of band
export const BAND_STRUT = L(0, 0, SCR_W, STRUT_H);

/** The frame the band stops being a window. Chrome, corners and shadow die here. */
export const CLAIM = 404;
export const CLAIM_DUR = 24;
/** The frame the work area shrinks and everything below re-solves. */
export const REFLOW = 436;

export const panes: Pane[] = [
  // ---- the band, regime one: a window. It loses. -------------------------
  {
    id: 'band1',
    kind: 'band',
    seed: 1,
    from: 48,
    to: 357,
    z: 5,
    ghost: true,
    zKeys: [
      { at: 48, z: 5 },
      { at: 184, z: 5 }, // a window maximizes on top of it: gone
      { at: 246, z: 90 }, // pinned on top, and now in the way of everything
    ],
    keys: [{ at: 48, dur: 8, r: BAND_FLOAT }],
  },

  // ---- the band, regime two: the same rectangle, no longer a window. -----
  {
    id: 'band2',
    kind: 'band',
    seed: 1,
    from: 398,
    to: 900,
    z: 90,
    keys: [
      { at: 398, dur: 6, r: BAND_FLOAT },
      { at: CLAIM, dur: CLAIM_DUR, r: BAND_STRUT },
    ],
  },

  // ---- act one: the screen in use, then the burial ------------------------
  {
    id: 'a0',
    kind: 'grid',
    seed: 3,
    from: 84,
    to: 354,
    z: 8,
    ghost: true,
    keys: [{ at: 84, dur: 9, r: L(690, 620, 700, 420) }],
  },
  {
    id: 'a1',
    kind: 'doc',
    seed: 17,
    from: 120,
    to: 352,
    z: 9,
    ghost: true,
    keys: [{ at: 120, dur: 9, r: L(60, 470, 580, 570) }],
  },
  {
    id: 'a',
    kind: 'doc',
    seed: 7,
    from: 146,
    to: 360,
    z: 10,
    ghost: true,
    keys: [
      { at: 146, dur: 9, r: L(96, 118, 860, 600) },
      { at: 352, dur: 8, r: L(96, 148, 860, 600) },
    ],
  },
  {
    id: 'b',
    kind: 'doc',
    seed: 22,
    from: 184,
    to: 358,
    z: 20,
    ghost: true,
    scroll: { a: 196, b: 348, from: 0, to: -430 },
    keys: [{ at: 184, dur: 10, r: FULL }],
  },
  {
    id: 'c',
    kind: 'grid',
    seed: 31,
    from: 300,
    to: 356,
    z: 30,
    ghost: true,
    keys: [{ at: 300, dur: 9, r: L(470, 30, 900, 660) }],
  },

  // ---- the desktop, tiled, in use ----------------------------------------
  {
    id: 'q1',
    kind: 'doc',
    seed: 41,
    from: 352,
    to: 478,
    z: 11,
    ghost: true,
    keys: [
      { at: 352, dur: 9, r: Q1 },
      { at: REFLOW, dur: 10, r: R1 },
    ],
  },
  {
    id: 'q2',
    kind: 'grid',
    seed: 52,
    from: 358,
    to: 478,
    z: 12,
    ghost: true,
    keys: [
      { at: 358, dur: 9, r: Q2 },
      { at: REFLOW + 3, dur: 10, r: R2 },
    ],
  },
  {
    id: 'q3',
    kind: 'solid',
    seed: 63,
    from: 364,
    to: 478,
    z: 13,
    ghost: true,
    keys: [
      { at: 364, dur: 9, r: Q3 },
      { at: REFLOW + 6, dur: 10, r: R3 },
    ],
  },
  {
    id: 'q4',
    kind: 'doc',
    seed: 74,
    from: 370,
    to: 704,
    z: 14,
    ghost: true,
    keys: [
      { at: 370, dur: 9, r: Q4 },
      { at: REFLOW + 9, dur: 10, r: R4 },
      // and then it maximizes, and stops dead at the line
      { at: 482, dur: 9, r: MAXW },
      { at: 522, dur: 9, r: HALF_L },
      { at: 558, dur: 9, r: TH1 },
      { at: 596, dur: 9, r: MAXW },
    ],
  },

  // ---- the proof: layout churn under a line that never moves --------------
  {
    id: 'd',
    kind: 'grid',
    seed: 85,
    from: 522,
    to: 600,
    z: 15,
    ghost: true,
    keys: [
      { at: 522, dur: 9, r: HALF_R },
      { at: 558, dur: 9, r: TH2 },
    ],
  },
  {
    id: 'e',
    kind: 'solid',
    seed: 96,
    from: 558,
    to: 598,
    z: 16,
    ghost: true,
    keys: [{ at: 558, dur: 9, r: TH3 }],
  },

  // a cascade, stepping down and right — the first one starts on the line
  {
    id: 'x1',
    kind: 'doc',
    seed: 107,
    from: 632,
    to: 700,
    z: 21,
    ghost: true,
    keys: [
      { at: 632, dur: 8, r: L(70, WORK_Y, 900, 560) },
      { at: 680, dur: 9, r: MAXW },
    ],
  },
  {
    id: 'x2',
    kind: 'grid',
    seed: 118,
    from: 642,
    to: 700,
    z: 22,
    ghost: true,
    keys: [
      { at: 642, dur: 8, r: L(130, WORK_Y + 40, 900, 560) },
      { at: 680, dur: 9, r: MAXW },
    ],
  },
  {
    id: 'x3',
    kind: 'solid',
    seed: 129,
    from: 652,
    to: 700,
    z: 23,
    ghost: true,
    keys: [
      { at: 652, dur: 8, r: L(190, WORK_Y + 80, 900, 560) },
      { at: 680, dur: 9, r: MAXW },
    ],
  },
  {
    id: 'x4',
    kind: 'solid',
    seed: 140,
    from: 662,
    to: 796,
    z: 24,
    ghost: true,
    keys: [
      { at: 662, dur: 8, r: L(250, WORK_Y + 120, 900, 560) },
      { at: 680, dur: 9, r: MAXW },
      { at: 716, dur: 9, r: ROW_T },
      { at: 754, dur: 9, r: MAXW },
    ],
  },
  {
    id: 'y1',
    kind: 'doc',
    seed: 151,
    from: 716,
    to: 790,
    z: 19,
    ghost: true,
    keys: [{ at: 716, dur: 9, r: ROW_B }],
  },

  // ---- what you are left with --------------------------------------------
  {
    id: 'card',
    kind: 'card',
    seed: 0,
    from: 802,
    to: 900,
    z: 40,
    ghost: true,
    keys: [{ at: 802, dur: 13, r: MAXW }],
  },
];

// --- the column's words -----------------------------------------------------
export type Card = { a: number; b: number; main: string; sub?: string };

export const cards: Card[] = [
  { a: 26, b: 142, main: 'You put a monitor on your second screen.' },
  {
    a: 150,
    b: 242,
    main: 'The first window buries it.',
    sub: 'overlapping is what a window is for',
  },
  {
    a: 250,
    b: 344,
    main: 'Pin it on top and it is in the way.',
    sub: 'of everything, permanently',
  },
  { a: 350, b: 400, main: 'Monitorly is not a window.' },
  {
    a: 406,
    b: 474,
    main: 'It reserves the strip.',
    sub: 'a Windows AppBar — the mechanism the taskbar itself uses',
  },
  {
    a: 480,
    b: 576,
    main: 'Windows behave as if the screen ends at the band.',
    sub: 'maximized windows stop at it',
  },
  {
    a: 582,
    b: 678,
    main: 'Nothing covers it.',
    sub: 'and nothing has to be moved out of the way',
  },
  {
    a: 684,
    b: 784,
    main: 'It never takes focus.',
    sub: 'not in Alt+Tab, not in the taskbar, never elevated',
  },
];

// --- the engine talking to itself -------------------------------------------
export type LogLine = { at: number; tag: string; text: string; lit?: boolean };

export const logLines: LogLine[] = [
  { at: 20, tag: 'region', text: 'screen 1440 × 1080' },
  { at: 48, tag: 'window', text: 'open   monitorly' },
  { at: 84, tag: 'window', text: 'open' },
  { at: 120, tag: 'window', text: 'open' },
  { at: 146, tag: 'window', text: 'open' },
  { at: 184, tag: 'window', text: 'open → maximize' },
  { at: 246, tag: 'z-order', text: 'HWND_TOPMOST' },
  { at: 300, tag: 'window', text: 'open   (occluded)' },
  { at: 352, tag: 'layout', text: 'retile 4' },
  { at: CLAIM, tag: 'appbar', text: 'SHAppBarMessage', lit: true },
  { at: 416, tag: 'appbar', text: 'ABM_SETPOS  edge = ABE_TOP', lit: true },
  { at: 428, tag: 'style', text: 'WS_EX_NOACTIVATE' },
  { at: REFLOW, tag: 'system', text: 'WM_SETTINGCHANGE', lit: true },
  { at: 448, tag: 'workarea', text: '1440 × 867', lit: true },
  { at: 482, tag: 'window', text: 'maximize → 1440 × 867' },
  { at: 522, tag: 'layout', text: 'split V' },
  { at: 558, tag: 'layout', text: 'retile 3' },
  { at: 596, tag: 'window', text: 'maximize → 1440 × 867' },
  { at: 632, tag: 'window', text: 'open × 4' },
  { at: 680, tag: 'window', text: 'maximize → 1440 × 867' },
  { at: 716, tag: 'layout', text: 'split H' },
  { at: 754, tag: 'window', text: 'maximize → 1440 × 867' },
  { at: 790, tag: 'appbar', text: 'ABE_TOP  1440 × 213  held', lit: true },
];

// --- sound ------------------------------------------------------------------
// Every cue fires two frames ahead of its movement: the ear is quicker than the eye.
export const ticks = [4, 246, 786, 791, 796];
export const snaps = [
  46, 82, 118, 144, 298, 350, 356, 362, 368, 520, 556, 630, 640, 650, 660, 714, 800,
];
export const slams = [182, 434, 480, 594, 678, 752];
export const sweeps = [398];
export const chimes = [802];

/** The blue line flares when something hits it. */
export const lineHits = [434, 445, 480, 594, 678, 752];
