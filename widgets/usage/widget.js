const card = document.getElementById('card');
const value = document.getElementById('value');
const lit = document.getElementById('lit');
const tempRead = document.getElementById('tempRead');
const tempValue = document.getElementById('tempValue');
const tempUnit = document.getElementById('tempUnit');
const clockEl = document.getElementById('clock');

// Secondary readings, revealed only on hover. Fan duty, pump duty, whatever the panel's
// author bound — the tile stays uncluttered at a glance and answers in full up close.
const showDetails = CutoutKit.details(card);
const detail = {};

const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit ?? '%';
  tempUnit.textContent = cfg.tempUnit ?? '°';
});

cutout.onData(d => {
  for (const n of [1, 2, 3]) {
    if (d['detail' + n] === undefined) continue;
    detail[n] = d['detail' + n];
  }

  showDetails([1, 2, 3].map(n => ({
    label: s['detail' + n + 'Label'] || '',
    value: detail[n],
    unit: s['detail' + n + 'Unit'] || ''
  })));

  if (d.value !== undefined) {
    value.textContent = CutoutKit.format(d.value);

    const level = CutoutKit.threshold(d.value, s);
    card.classList.toggle('warn', level === 'warn');
    card.classList.toggle('critical', level === 'critical');

    // Never quite empty: a part reading 0.4% is running, and a meter with nothing lit
    // says the tile is broken rather than that the part is quiet.
    const fraction = CutoutKit.fraction(d.value, s);
    lit.style.width = Math.max(3, fraction * 100).toFixed(1) + '%';
  }

  if (d.clock !== undefined) {
    const mhz = Number(d.clock);

    // Same rule as temperature: a part that cannot report a clock says nothing rather
    // than zero, and "0 MHz" beside a running load would be a lie.
    if (d.clock === null || isNaN(mhz) || mhz <= 0) {
      clockEl.hidden = true;
    } else {
      clockEl.hidden = false;
      clockEl.textContent = (s.clockUnit === 'ghz')
        ? (mhz / 1000).toFixed(2) + ' GHz'
        : Math.round(mhz).toLocaleString() + ' MHz';
    }
  }

  if (d.temp === undefined) return;

  // A part whose temperature cannot be read — an AMD package temperature with no ring0
  // driver, say — reports nothing rather than zero, and a tile reading "0°" would be a
  // lie. No reading, no number.
  if (d.temp === null || isNaN(Number(d.temp))) { tempRead.hidden = true; return; }

  const n = Number(d.temp);
  tempRead.hidden = false;
  tempValue.textContent = n.toFixed(0);

  const warn = s.tempWarn ?? 70;
  const critical = s.tempCritical ?? 80;

  const colour = gradeColour(n, warn, critical);
  tempValue.style.color = colour;
  tempUnit.style.color = colour;
  // Never 'hot': the kit owns that class for "the pointer is over this card", and
  // reusing it here meant every temperature push below the threshold stripped the
  // hover state off the tile a second after the pointer arrived.
  card.classList.toggle('temp-critical', n >= critical);
});

/**
 * The colour is the gauge: quiet below the warn threshold, yellow at it, red at critical,
 * and mixed across the ten degrees between.
 *
 * Graded rather than stepped because the interesting part is the approach. A tile that
 * flips from grey to red at eighty tells you only that you are already there, while one
 * that warms through the seventies shows the climb — which is the difference between
 * noticing a cooling problem and being told about it. Mixed through the theme's own warn
 * and critical tokens, so switching template carries it.
 */
function gradeColour(n, warn, critical) {
  if (n < warn) return 'var(--cutout-ink-dim)';
  if (n >= critical) return 'var(--cutout-critical)';

  const t = (n - warn) / Math.max(1e-6, critical - warn);
  return `color-mix(in oklab, var(--cutout-critical) ${Math.round(t * 100)}%, var(--cutout-warn))`;
}

cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
