/*
  Two peripherals, one cell.

  Every value is remembered between pushes rather than read off the current one. The host
  only sends inputs whose values *changed*, and a battery is the slowest-moving reading on
  the band — a charge that holds at 75% for an hour is sent once, so a row that rendered
  from the latest push alone would show its number briefly and then blank for the rest of
  the session.
*/

const card = document.getElementById('card');

const rows = {
  a: {
    row: document.getElementById('row-a'),
    name: document.getElementById('name-a'),
    pct: document.getElementById('pct-a'),
    fill: document.getElementById('fill-a'),
    keys: { level: 'value', charging: 'charging', online: 'online' },
    label: () => s.label ?? 'Mouse'
  },
  b: {
    row: document.getElementById('row-b'),
    name: document.getElementById('name-b'),
    pct: document.getElementById('pct-b'),
    fill: document.getElementById('fill-b'),
    keys: { level: 'second', charging: 'secondCharging', online: 'secondOnline' },
    label: () => s.secondLabel ?? 'Headset'
  }
};

const state = {};

/*
  Declared before it is bound, and assigned rather than initialised.

  CutoutKit.bindSettings applies the settings immediately, so the callback runs during this
  very statement — and a `const s = CutoutKit.bindSettings(...)` would still be in its
  temporal dead zone when render() reached for it. The throw is swallowed by the frame's
  error handler, so the only symptom is a cell that draws nothing at all. The animation
  widget documents the same trap; this is the same shape of mistake.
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
  for (const key of Object.keys(rows)) draw(rows[key]);
}

function draw(row) {
  const level = num(state[row.keys.level]);

  // A second device is optional. With nothing bound to it the row is not drawn at all,
  // so the same widget serves one peripheral without leaving a permanent empty half.
  if (level === null && row === rows.b) {
    row.row.hidden = true;
    return;
  }
  row.row.hidden = false;
  row.name.textContent = row.label();

  // Explicitly 0, not merely absent. A device that has never reported is unknown; one
  // that reported 0 is switched off, and those are different things to say.
  const offline = num(state[row.keys.online]) === 0;
  const charging = num(state[row.keys.charging]) === 1;

  row.row.classList.toggle('offline', offline);

  if (offline) {
    row.pct.textContent = 'off';
    row.pct.className = 'pct';
    row.fill.style.width = '0%';
    row.fill.className = '';
    return;
  }

  if (level === null) {
    row.pct.textContent = '—';
    row.pct.className = 'pct';
    row.fill.style.width = '0%';
    row.fill.className = '';
    return;
  }

  const clamped = Math.max(0, Math.min(100, level));

  // Whole percent. The mouse resolves to about 0.4% and the headset to 25%, so a decimal
  // place would be presenting the arithmetic rather than the measurement.
  row.pct.textContent = (charging ? '⚡ ' : '') + Math.round(clamped) + '%';
  row.fill.style.width = clamped + '%';

  const level_ = severity(clamped, charging);
  row.pct.className = 'pct' + (level_ ? ' ' + level_ : '') + (charging ? ' charging' : '');
  row.fill.className = level_;
}

/* Thresholds are read live from settings so changing one in Settings recolours the bar
   without the panel being rebuilt. Charging suppresses them: a device on the cable is
   going up, and warning about where it currently sits would be noise. */
function severity(percent, charging) {
  if (charging) return '';
  if (percent <= (s.criticalBelow ?? 15)) return 'critical';
  if (percent <= (s.warnBelow ?? 30)) return 'warn';
  return '';
}

function num(v) {
  if (v === null || v === undefined) return null;
  const n = Number(v);
  return isNaN(n) ? null : n;
}

render();
