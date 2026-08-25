/*
  The devices, drawn.

  Each glyph is one <g> in a 32x32 box, mixing strokes and fills as the object needs — a
  headband cannot hold a liquid level, so nothing here pretends to be a vessel filling up.
  The glyph is drawn twice instead, dim and lit, and the lit copy is cropped from the
  bottom. The device illuminates as far as its charge reaches.

  Drawn rather than borrowed from an icon font. At 34px the stroke weight has to sit
  alongside a 27px numeral without either looking heavier, and a general-purpose icon set
  is drawn for neither that size nor that neighbour.
*/

const GLYPHS = {
  mouse: `
    <path d="M16 2.5c-5.2 0-8.5 4.2-8.5 10v8c0 5 3.6 8.5 8.5 8.5s8.5-3.5 8.5-8.5v-8c0-5.8-3.3-10-8.5-10z"
          fill="none" stroke="currentColor" stroke-width="2"/>
    <path d="M16 8v5" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>`,

  headset: `
    <path d="M6.5 20v-5C6.5 8.9 10.7 4.5 16 4.5S25.5 8.9 25.5 15v5"
          fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>
    <rect x="3" y="18" width="7" height="11" rx="3" fill="currentColor"/>
    <rect x="22" y="18" width="7" height="11" rx="3" fill="currentColor"/>`,

  keyboard: `
    <rect x="2.5" y="8.5" width="27" height="15" rx="2.5"
          fill="none" stroke="currentColor" stroke-width="2"/>
    <path d="M8 13h0M13 13h0M18 13h0M23 13h0M11 18.5h10"
          fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>`,

  controller: `
    <path d="M11 11h10c4.4 0 8 3.6 8 8 0 2.5-2 4.5-4.5 4.5-1.6 0-3-.8-3.9-2.1H12.4c-.9 1.3-2.3 2.1-3.9 2.1C6 23.5 4 21.5 4 19c0-4.4 3.6-8 7-8z"
          fill="none" stroke="currentColor" stroke-width="2"/>
    <path d="M9 16v4M7 18h4" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/>
    <circle cx="22.5" cy="17.5" r="1.4" fill="currentColor"/>`,

  battery: `
    <rect x="3" y="10" width="22" height="13" rx="3"
          fill="none" stroke="currentColor" stroke-width="2"/>
    <path d="M27.5 15v3" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round"/>`
};

/* Shown over the glyph while a device is on the cable. The one piece of iconography here
   that is a symbol rather than a portrait, because "charging" has no shape of its own. */
const BOLT = `
  <path d="M17.5 3 8 18h6l-1.5 11L22 14h-6l1.5-11z"
        fill="currentColor" stroke="var(--cutout-surface)" stroke-width="1.6"
        stroke-linejoin="round"/>`;

function glyph(name) {
  return GLYPHS[name] || GLYPHS.battery;
}
