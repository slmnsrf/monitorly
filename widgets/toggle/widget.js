/*
  A two-position switch between named display modes.

  The widget knows nothing about monitors. It sends an action id — "left" or "right" —
  and the host looks that id up in the user's own config and applies whatever display mode
  is bound there. That is the same rule every other action in Monitorly follows, and it is
  why a widget can offer to change a monitor setting without being trusted to.

  What it does own is honesty about the result. The host reads the display back after
  every write and pushes the answer as `active`; until that arrives the switch shows a
  pending state rather than the side that was clicked. A monitor that is asleep, or that
  has DDC/CI switched off in its own menu, ignores writes silently — so a switch that
  moved on click alone would spend its time confidently wrong.
*/

const card = document.getElementById('card');
const track = document.getElementById('switch');
const thumb = document.getElementById('thumb');
const leftButton = document.getElementById('left');
const rightButton = document.getElementById('right');
const modeNameEl = document.getElementById('modeName');

// The mode the host last reported, which is the display's answer and not our intention.
// Null means it could not be read; the switch shows no side lit rather than guessing.
let active = null;

// Set while a click is in flight, cleared by the next `active` push. Only suppresses a
// second click and dims the track — it never moves the thumb, because at this point we
// still do not know whether the write landed.
let pending = false;

const settings = CutoutKit.bindSettings(cfg => {
  leftButton.textContent = (cfg.leftLabel ?? 'DAILY').toUpperCase();
  rightButton.textContent = (cfg.rightLabel ?? 'TARKOV').toUpperCase();
  render();
});

function sideOf(mode) {
  if (mode === null || mode === undefined) return null;
  const left = settings.leftMode ?? 'daily';
  const right = settings.rightMode ?? 'tarkov';

  // Case-insensitive because the host's config keys are, and a mode written "Daily" in
  // one place and "daily" in another is the same mode to everyone except this comparison.
  const m = String(mode).toLowerCase();
  if (m === String(left).toLowerCase()) return 'left';
  if (m === String(right).toLowerCase()) return 'right';

  // A mode that is neither of ours: the display is in some third state, set from its own
  // menu or by another cell. Neither side is lit, which is the truth.
  return null;
}

function render() {
  const side = sideOf(active);

  // A mode neither side names -- the right-click one, typically -- says its own name in
  // place of the two labels. Nothing is invented: it is the name the host read back.
  const named = side === null && active !== null && active !== undefined;

  track.classList.toggle('right', side === 'right');
  track.classList.toggle('other', named);
  track.classList.toggle('unknown', side === null && !named);
  track.classList.toggle('pending', pending);

  modeNameEl.hidden = !named;
  if (named) modeNameEl.textContent = String(active).toUpperCase();

  leftButton.classList.toggle('on', side === 'left');
  rightButton.classList.toggle('on', side === 'right');
}

cutout.onData(d => {
  if (d.active === undefined) return;

  active = d.active;
  pending = false;
  render();
});

/*
  A click sends the action for the side that was clicked, not "the other side".

  Two labelled halves that each select themselves stay right whatever state the display is
  in — including the third states this widget cannot name, where "flip to the other one"
  has no defined answer. It also means a click on the side already active is harmless
  rather than a way to accidentally leave it.

  The firing is split across two events, and it has to be.

  An action needs the gesture token the host mints from a click it received itself, and
  that token arrives as a message — sent on mouse-up, delivered asynchronously. The DOM
  click event comes from the same input, forwarded into the frame, and the two race. Doing
  the obvious thing and calling invokeAction from a click handler therefore works or fails
  depending on which arrives first: the first click of a session tends to win, because the
  frame is still warming up, and every quick one after it loses and is refused for using
  a token that has already been spent.

  So the side is armed on mousedown, which always precedes both, and the action is sent
  from the gesture handler, which by definition runs after the token has landed.
*/
let armed = null;

function arm(side) {
  if (pending) return;
  armed = side;

  // A press that never becomes a click on this widget — dragged off, or released over
  // another cell — would otherwise leave the side armed, and the next gesture anywhere on
  // this tile would fire an action the user did not ask for.
  setTimeout(() => { if (armed === side) armed = null; }, 3000);
}

leftButton.addEventListener('mousedown', () => arm('left'));
rightButton.addEventListener('mousedown', () => arm('right'));


cutout.onGesture(() => {
  if (!armed || pending) return;

  const side = armed;
  armed = null;

  pending = true;
  render();

  cutout.invokeAction(side);

  // Nothing arrives if the mode is unbound, missing from config, or the display never
  // answers. Releasing the pending state after a moment lets the user try again instead
  // of leaving the cell inert until the next restart; the host says what went wrong.
  setTimeout(() => {
    if (!pending) return;
    pending = false;
    render();
  }, 4000);
});

/*
  The ambient starfield behind the control.

  Points drifting left, the near ones faster and brighter -- the same field the animation
  widget's `starfield` preset draws, reimplemented here because a cell is a single
  sandboxed frame and a widget cannot host another one. Drawn in the theme's ink so it
  re-colours with the template rather than being the colour it was born.

  Canvas rather than animated elements: this cell is on screen permanently, and one canvas
  repainting forty dots is far cheaper than the compositor tracking forty moving layers.
*/
const sky = document.getElementById('sky');
const ctx = sky.getContext('2d');

let ink = [232, 237, 245];
let w = 0, h = 0;
let stars = [];

const still = matchMedia('(prefers-reduced-motion: reduce)').matches;

cutout.onThemeChange(theme => {
  CutoutKit.applyTheme(theme);
  const parsed = parseColour(theme && theme.ink);
  if (parsed) ink = parsed;
});

/** '#E8EDF5' or 'rgba(...)' to [r,g,b]. Null for anything unparseable. */
function parseColour(value) {
  if (!value) return null;

  const hex = /^#([0-9a-f]{6})$/i.exec(String(value).trim());
  if (hex) {
    const n = parseInt(hex[1], 16);
    return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
  }

  const parts = /rgba?\(([^)]+)\)/i.exec(String(value));
  if (!parts) return null;

  const nums = parts[1].split(',').map(Number);
  return nums.length >= 3 && nums.every(n => !isNaN(n)) ? nums.slice(0, 3) : null;
}

function resize() {
  // Backing store in device pixels so the dots are not soft on a scaled display, with the
  // context scaled so the drawing below can keep thinking in CSS pixels.
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  w = card.clientWidth;
  h = card.clientHeight;
  sky.width = Math.max(1, Math.round(w * dpr));
  sky.height = Math.max(1, Math.round(h * dpr));
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

  // Density by area, so the field looks the same on a narrow cell as on a wide one, and
  // floored at a handful: rounding to zero on a small cell would draw nothing at all.
  const count = Math.max(8, Math.round((w * h) / 620));
  stars = Array.from({ length: count }, () => ({
    x: Math.random(),
    y: Math.random(),
    z: 0.25 + Math.random() * 0.75
  }));
}

let last = 0;

function frame(now) {
  const seconds = now / 1000;
  const dt = Math.min(0.05, last ? seconds - last : 0);
  last = seconds;

  ctx.clearRect(0, 0, w, h);

  for (const s of stars) {
    s.x -= dt * 0.06 * s.z;
    if (s.x < -0.02) { s.x = 1.02; s.y = Math.random(); }

    ctx.fillStyle = `rgba(${ink[0]}, ${ink[1]}, ${ink[2]}, ${0.14 + s.z * 0.5})`;
    ctx.beginPath();
    ctx.arc(s.x * w, s.y * h, s.z * 1.35, 0, Math.PI * 2);
    ctx.fill();
  }

  if (!still) requestAnimationFrame(frame);
}

new ResizeObserver(resize).observe(card);
resize();

// Reduced motion still gets the field, just not the drift. A blank background would be a
// worse answer than a still one.
if (still) frame(0); else requestAnimationFrame(frame);

// Reports the card's rect so the host makes the band hit-testable here. Without it the
// clicks above never happen: the overlay is click-through everywhere it has not been told
// a widget lives. The card takes no click handler of its own — the two halves have them.
CutoutKit.interactive(card);

render();
