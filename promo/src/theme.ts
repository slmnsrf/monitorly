/**
 * The film's palette and type, in one place.
 *
 * One colour, and it is earned: the film is monochrome — black, greys, off-white — until
 * the turn, and the first colour in it is the blue strike through "a window", which then
 * becomes the AppBar line itself. Blue means Monitorly and never appears while the film is
 * still about the problem, so the argument survives with the sound off — which is how a
 * README video is watched about half the time. The band capture brings its own orange sun;
 * that is the product's colour, not the film's.
 */
export const C = {
  bg: '#07090E',
  bgLift: '#0D1017',

  // Window slabs. Windows are noise in this film, so they get the quiet greys.
  slab1: '#161A21',
  slab2: '#1C212B',
  slab3: '#12161D',
  slabEdge: '#2B3342',
  slabTitle: 'rgba(255,255,255,0.045)',
  slabInk: '#414B5C', // the giant word on a slab: legible, but clearly not the protagonist

  ink: '#ECF1F8',
  inkDim: '#77828F',
  inkFaint: '#3E4654',

  // Monitorly. The icon's own accent, so the film and the product are visibly one thing.
  accent: '#4E9BFA',
  accentGlow: 'rgba(78, 155, 250, 0.5)',
  accentSoft: 'rgba(78, 155, 250, 0.22)',

  // The band capture's own flat background (#121018), for extending it to full width.
  bandBg: '#121018',
} as const;

/**
 * Bahnschrift for display: DIN 1451's descendant — road-signage type, the typography of
 * reserved space and painted regulation lines, which is what the film is about. A Windows
 * system face for a Windows-native app, with true condensed instances for the colossal
 * settings. Segoe was rejected as the default nobody chose.
 *
 * Cascadia Mono for data: the protagonist is a readout, and its digits tick in tabular
 * mono because that is the shape sensor numbers are trusted in.
 *
 * All local faces. The video renders once on this machine and ships as an MP4.
 */
export const F = {
  display: '"Bahnschrift", "Segoe UI", sans-serif',
  mono: '"Cascadia Mono", "Consolas", ui-monospace, monospace',
} as const;

/**
 * Bahnschrift's condensed cut, reached through the variable axes. The named instance
 * ("Bahnschrift Condensed") does not resolve in headless Chrome — it silently falls back
 * to the regular width, which is wide enough to push a row of 150px words off the frame —
 * so the wdth axis is set explicitly.
 */
export const COND = {
  fontFamily: 'Bahnschrift',
  fontWeight: 700,
  fontStretch: '75%',
} as const;

export const FPS = 30;
export const W = 1920;
export const H = 1080;

/**
 * The reserved strip's geometry — real, and constant from the moment the line draws to the
 * end of the film. The band capture's content is 149px tall (below that the capture is the
 * physical screen edge), the line sits directly above it, and nothing in the film crosses
 * it again. The film obeys the product's rule; that is the whole point.
 */
export const LINE_Y = 927; // top of the 3px line
export const BAND_TOP = 930; // top of the band strip; 150px of it to the bottom edge
