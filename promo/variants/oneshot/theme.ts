// ONESHOT — one continuous fall, no cuts.
//
// The world is a vertical column of type ~11,000px tall and the camera falls down it for
// nineteen seconds, is stopped dead by a line, and never gets past it again. Everything
// after that stop happens above the line, because that is the product.
//
// Colour: the film is the grey of screen furniture — window chrome, empty desktop, poured
// concrete. Nothing in it is lit. Then one strip at the bottom is, and it is the only lit
// thing in thirty seconds. Blue arrives only when Monitorly does.
//
// Type: Impact for the fall. It is the most condensed face on the machine, so a word set
// in it at column width is a solid ribbon — which is what falling type wants to be, and
// which is also, conveniently, exactly how a window occludes: as a filled rectangle the
// shape of a word. Cascadia Mono, small and sparse, for anything the machine says.

export const DISPLAY = 'Impact, "Haettenschweiler", "Arial Narrow Bold", sans-serif';
export const MONO = '"Cascadia Mono", Consolas, monospace';

export const C = {
  /** poured concrete — the colour of nothing on a screen */
  ground: '#C6CBD2',
  groundDeep: '#B4BAC3',
  ink: '#0E1116',
  ink70: 'rgba(14,17,22,0.72)',
  ink45: 'rgba(14,17,22,0.45)',
  ink22: 'rgba(14,17,22,0.22)',
  ink10: 'rgba(14,17,22,0.10)',
  /** the slabs: window chrome grey, heavy enough against the ground to read as mass */
  slab: '#848B95',
  slabDark: '#6C737D',
  slabMid: '#939AA4',
  slabInk: '#F2F4F7',
  /** Monitorly. First colour in the film, at 13.6s, and never used before. */
  blue: '#1D5FE0',
  blueLit: '#4E9BFA',
  /** the reserved strip */
  strip: '#121018',
};

export const W = 1920;
export const H = 1080;
export const FPS = 30;
export const DUR = 900;

/** Screen y of the reserved edge. Below it belongs to the band, from frame DOCK on.
 *  254 is exactly band.png cropped 10px in on every side (its 1px chrome and its rounded
 *  corners) and scaled to 1920 wide, so the strip is filled edge to edge with no seam. */
export const LINE_Y = 826;
export const STRIP_H = H - LINE_Y; // 254
export const BAND_SCALE = 1920 / 1060;

/** World y of the line, before it is handed over to screen space. */
export const FLOOR = 9200;

/** The frame the fall is arrested. Camera y is FLOOR - (LINE_Y - 540) here, at z = 1. */
export const DOCK = 570;
