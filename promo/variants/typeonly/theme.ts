// Two voices, two worlds.
//
// The film has exactly two typefaces and they argue with each other:
//   DISPLAY  Arial Black — the windows. Mass, opacity, appetite. A word set in it is a
//            solid plane the shape of a letter, and that is literally how it occludes.
//   MONO     Cascadia Mono — the monitor. Precision, tabular digits, the voice of a
//            readout. It never shouts and it is never the thing doing the covering.
//
// And two worlds: PAPER for the problem (things covering things is a printer's problem
// as much as a window manager's), SCREEN for the answer. The wipe between them is the
// only transition in the film.

export const DISPLAY = '"Arial Black", "Arial Bold", Arial, sans-serif';
export const MONO = '"Cascadia Mono", Consolas, monospace';

export const PAPER = {
  bg: '#F1EEE7',
  ink: '#101114',
  soft: '#8A867C',
};

export const SCREEN = {
  bg: '#0B0D10',
  ink: '#EFF1F4',
  soft: '#6E7681',
  accent: '#4E9BFA',
  warm: '#F5A623',
};

export const W = 1920;
export const H = 1080;

// The reserved strip: everything below this y belongs to the band from the wipe onward.
export const LINE_Y = 906;
export const RULE_H = 10;
