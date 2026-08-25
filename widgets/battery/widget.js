/*
  Two peripherals, one cell.

  Every value is remembered between pushes rather than read off the current one. The host
  only sends inputs whose values *changed*, and a battery is the slowest-moving reading on
  the band — a charge that holds at 75% for an hour is sent once, so a row rendered from the
  latest push alone would show its number briefly and blank for the rest of the session.
*/

const card = document.getElementById('card');
const rowsHost = document.getElementById('rows');

const rows = {
  a: build('row-a', { level: 'value', charging: 'charging', online: 'online' },
           () => s.icon ?? 'mouse', () => s.label ?? 'Mouse'),
  b: build('row-b', { level: 'second', charging: 'secondCharging', online: 'secondOnline' },
           () => s.secondIcon ?? 'headset', () => s.secondLabel ?? 'Headset')
};

function build(id, keys, icon, label) {
  const el = document.getElementById(id);
  return {
    el,
    keys, icon, label,
    vessel: el.querySelector('.vessel'),
    lit: el.querySelector('.lit'),
    litWrap: el.querySelector('.lit-wrap'),
    bolt: el.querySelector('.bolt'),
    pct: el.querySelector('.pct'),
    unit: el.querySelector('.unit'),
    drawn: null
  };
}

const state = {};

/*
  Declared before it is bound, and assigned rather than initialised.

  CutoutKit.bindSettings applies the settings immediately, so the callback runs during this
  very statement — and a `const s = CutoutKit.bindSettings(...)` would still be in its
  temporal dead zone when render() reached for it. The throw is swallowed by the frame's
  error handler, so the only symptom is a cell that draws nothing at all.
*/
let s = {};
s = CutoutKit.bindSettings(next => { s = next; render(); });

cutout.onData(values => {
  if (values && typeof values === 'object' && !Array.isArray(values)) {
    Object.assign(state, values);
  } else {
    state.value = values;
  }
  render();
});

cutout.onStale(stale => {
  const any = stale && typeof stale === 'object'
    ? Object.values(stale).some(Boolean)
    : Boolean(stale);
  card.classList.toggle('stale', any);
});

cutout.onThemeChange(CutoutKit.applyTheme);

function render() {
  // The second device earns its row only while it has something to report. Switched off,
  // out of range, or never seen all read the same from across a room -- there is no charge
  // to show -- and the mouse takes the space instead, at the larger size.
  const hasSecond = speaks(rows.b);
  rows.b.el.hidden = !hasSecond;
  rowsHost.classList.toggle('solo', !hasSecond);

  draw(rows.a);
  if (hasSecond) draw(rows.b);
}

/* Whether a device is both present and awake. */
function speaks(row) {
  return num(state[row.keys.level]) !== null && num(state[row.keys.online]) !== 0;
}

function draw(row) {
  paintGlyph(row);

  const level = num(state[row.keys.level]);

  // Explicitly 0, not merely absent. A device that has never reported is unknown; one that
  // reported 0 is switched off, and those are different things to say.
  const offline = num(state[row.keys.online]) === 0;
  const charging = num(state[row.keys.charging]) === 1;

  row.el.className = 'row';
  row.el.setAttribute('aria-label', row.label());

  if (offline) {
    row.el.classList.add('offline');
    row.pct.textContent = 'off';
    row.litWrap.style.setProperty('--level', '0%');
    return;
  }

  if (level === null) {
    row.pct.textContent = '—';
    row.litWrap.style.setProperty('--level', '0%');
    return;
  }

  const clamped = Math.max(0, Math.min(100, level));

  // Whole percent. The mouse resolves to about 0.4% and the headset to 25%, so a decimal
  // place would be presenting the arithmetic rather than the measurement.
  row.pct.textContent = Math.round(clamped);

  // A custom property rather than height directly, so the charging keyframes can swing the
  // fill around the real level without the two fighting over the same declaration.
  row.litWrap.style.setProperty('--level', clamped + '%');

  if (charging) row.el.classList.add('charging');
  else if (clamped <= (s.criticalBelow ?? 15)) row.el.classList.add('critical');
  else if (clamped <= (s.warnBelow ?? 30)) row.el.classList.add('warn');
}

/* Re-drawn only when the chosen device changes, so a settings push does not rebuild two
   SVGs a second for the life of the session. */
function paintGlyph(row) {
  const name = row.icon();
  if (row.drawn === name) return;
  row.drawn = name;

  const art = glyph(name);
  row.vessel.innerHTML = art;
  row.lit.innerHTML = art;
  row.bolt.innerHTML = BOLT;
}

function num(v) {
  if (v === null || v === undefined) return null;
  const n = Number(v);
  return isNaN(n) ? null : n;
}

render();
