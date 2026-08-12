/**
 * One grid. Every x and y in the film derives from this object.
 * Print films die on 2px misalignments, so nothing is hand-typed twice.
 */

export const FPS = 30;
export const DURATION = 900; // 30.00s

// ---------------------------------------------------------------- the sheet
export const W = 1920;
export const H = 1080;

const MARGIN = 96; // outer trim margin, left and right
const TOP = 74;
const GUTTER = 84; // the fold: 42 either side of centre

export const GRID = {
  margin: MARGIN,
  top: TOP,
  fold: W / 2, // 960
  gutter: GUTTER,

  // left page (statement): headline, deck, byline
  L: { x: MARGIN, w: W / 2 - GUTTER / 2 - MARGIN }, // 96 .. 918  (822 wide)
  // right page (argument): two columns of body text
  R: { x: W / 2 + GUTTER / 2, w: W / 2 - GUTTER / 2 - MARGIN }, // 1002 .. 1824

  // two columns on the right page
  colGap: 36,
  get colW() {
    return (this.R.w - this.colGap) / 2;
  }, // 393

  // vertical — both pages' text blocks start on the same line
  kickerY: TOP, // 74
  ruleY: 118, // hairline under the kicker, full spread
  headY: 150,
  bodyTop: 150, // first line box of the columns, level with the headline
  lh: 34, // body leading
  linesAct1: 26, // 150 + 26*34 = 1034 — runs right off the bottom trim
  linesAct2: 21, // 150 + 21*34 =  864 — clears the folio rule with air

  // the folio: a strip at the foot that nothing prints over
  folioRuleY: 898,
  bandY: H - 160, // 920 — the plate bleeds off the bottom trim
  bandX: MARGIN, // 96
  bandW: 1080, // NATIVE. never upscaled, so the readouts stay sharp
  bandH: 160,
} as const;

// ---------------------------------------------------------------- the ink
export const C = {
  paper: '#F0EADE',
  paperDeep: '#E7E0D1', // in the fold
  ink: '#16130F',
  inkSoft: '#4B443A',
  inkFaint: '#8A8172',
  rule: '#C6BCA8',
  ruleFaint: '#DAD2C1',
  red: '#B03A2E', // editorial vermilion: section marks, rules, the folio line
  // window slabs are cool neutrals so they read as foreign objects on warm paper
  slab: '#D6D6DB',
  slabBar: '#BFBFC6',
  slabInk: '#6E6E77',
} as const;

// ---------------------------------------------------------------- the type
// Sitka is Matthew Carter's optical-size family: a different cut drawn for each
// size band. Using the right cut at the right size IS the hierarchy here.
export const F = {
  banner: '"Sitka Banner", Georgia, serif', // headline, masthead
  display: '"Sitka Display", Georgia, serif', // deck, pull quote
  heading: '"Sitka Heading", Georgia, serif', // subheads
  subheading: '"Sitka Subheading", Georgia, serif',
  text: '"Sitka Text", Georgia, serif', // body columns
  small: '"Sitka Small", Georgia, serif', // captions
  mono: '"Cascadia Mono", Consolas, monospace', // furniture: folio, figs, credits
} as const;
