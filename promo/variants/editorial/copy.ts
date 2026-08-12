/**
 * Every line is hand-set: the breaks are decided here, not by the browser.
 * That is what lets the columns visibly give up five lines at the turn without
 * animating a container height (which clips mid-x-height and looks like a bug).
 *
 * Nothing here claims anything the README does not.
 */

// ------------------------------------------------------------- left page, act 1
export const KICKER_1 = 'SCREEN REAL ESTATE';
export const HEAD_1 = ['The window', 'always wins.'];
export const DECK_1 = [
  'Put a system monitor on your second screen and the',
  'first window you open buries it. Pin it on top instead',
  'and it is in the way of everything.',
];
export const BYLINE = 'MONITORLY  ·  A HARDWARE MONITOR THAT IS NOT A WINDOW';

// ------------------------------------------------------------- left page, act 2
export const KICKER_2 = 'THE MECHANISM';
export const HEAD_2 = ['So it is not', 'a window.'];
// Two lines, not three: "Windows behaves as if the screen ends there" is
// delivered later by STOP_NOTE, planted on the boundary where it means something.
export const DECK_2 = [
  'It registers a strip of the monitor as a Windows AppBar —',
  'the same mechanism the taskbar itself uses.',
];

// ------------------------------------------------------------- the pull quote
export const QUOTE = ['Windows overlap.', "Columns don't."];
export const QUOTE_SUB =
  'That is not a flaw in the app. Overlapping is what a window is for.';

// ------------------------------------------------------------- body columns
// 26 lines each. Act 1 sets all 26 and runs off the bottom trim; act 2 sets 21
// and clears the folio rule. Index 20 ends a sentence and index 21 is blank in
// both columns, so the shortened setting still ends on a finished thought — the
// text gives up five lines and loses nothing.
export const COL_A = [
  'You put a system monitor on your second',
  'screen. It is useful for about a minute.',
  'Then you open a browser. The browser is',
  'a window, and the window covers it.',
  '',
  'So you pin it on top instead. Now it',
  'floats over the browser, over the editor,',
  'over the game, over everything, and you',
  'spend the day moving it out of your own',
  'way. Neither way works for long.',
  '',
  'That is not a flaw in the app. Windows',
  'overlap because overlapping is what a',
  'window is for. A window that refused',
  'to overlap would simply be a broken',
  'window, and you would file a bug',
  'against it.',
  '',
  'The problem is not the monitor. The',
  'problem is that it was ever a window',
  'at all.',
  '',
  'It was handed the same rules as the',
  'thing burying it, and then asked to',
  'win a fight those rules do not allow',
  'it to win.',
];

export const COL_B = [
  'Monitorly is not a window. It registers',
  'a strip of a monitor as a Windows',
  'AppBar — the same mechanism that the',
  'taskbar itself uses — and Windows then',
  'behaves as if the screen ends there.',
  '',
  'Maximized windows stop at the band.',
  'Nothing covers it. Nothing has to be',
  'moved out of the way. It never steals',
  'focus, and it stays out of Alt+Tab',
  'and out of the taskbar.',
  '',
  'Inside the strip: live weather with an',
  'animated sky that follows the real',
  'sunrise and sunset, CPU and GPU load',
  'and temperature, memory, disk and',
  'network, and an ambient animation.',
  '',
  'Every cell is a small HTML page you',
  'can open in a text editor and',
  'rewrite.',
  '',
  'It is free, it is open source, and it',
  'does not run as administrator, and',
  'there is nothing you need to set up',
  'before it works.',
];

// ------------------------------------------------------------- figure captions
export const FIG_1 = 'FIG. 1 — The monitor, buried.';
export const FIG_2 = 'FIG. 2 — The monitor, pinned. Worse.';
export const FIG_3 = 'FIG. 3 — Maximized. It stops here.';
export const STOP_NOTE = 'WINDOWS BEHAVES AS IF THE SCREEN ENDS HERE';

// ------------------------------------------------------------- the folio
export const FOLIO_RUNNING = 'MONITORLY';
export const FOLIO_SECTION = 'THE EDGE OF THE SCREEN';
export const FOLIO_NO = '01';
export const FOLIO_CAP_TITLE = 'THE FOLIO';
export const FOLIO_CAP = [
  'Every page keeps a strip at its foot that',
  'nothing prints over. Now your screen does too.',
];

// ------------------------------------------------------------- colophon
export const END_WORD = 'Monitorly';
export const END_LINE = 'Not a window.';
export const END_URL = 'github.com/slmnsrf/monitorly';
export const END_CREDITS =
  'FREE  ·  OPEN SOURCE  ·  MIT  ·  WINDOWS 10 & 11  ·  NO ADMINISTRATOR  ·  SET IN SITKA';
