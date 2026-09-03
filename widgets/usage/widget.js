const card = document.getElementById('card');
const value = document.getElementById('value');
const lit = document.getElementById('lit');
const tempRead = document.getElementById('tempRead');
const tempValue = document.getElementById('tempValue');
const tempUnit = document.getElementById('tempUnit');
const clockEl = document.getElementById('clock');
const vramRead = document.getElementById('vramRead');
const vramValue = document.getElementById('vramValue');
const vramOf = document.getElementById('vramOf');
const vramTotalEl = document.getElementById('vramTotal');
const vramUnitEl = document.getElementById('vramUnit');

// Secondary readings, revealed only on hover. Fan duty, pump duty, whatever the panel's
// author bound — the tile stays uncluttered at a glance and answers in full up close.
const showDetails = CutoutKit.details(card);
const detail = {};

/*
  The three readings that outlive the push they arrived on.

  Widgets are only sent inputs whose values *changed*, so none of these can be read off the
  current push. A capacity is a constant that arrives once in a session and never again, and
  the other two are redrawn on every push — the clock because it may be sitting in the hover
  panel, which is rebuilt whole each time, and memory because which of it and the clock holds
  the reading row depends on both.
*/
let clockMhz = null;
let vramMb = null;
let vramCapacityMb = null;

const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit ?? '%';
  tempUnit.textContent = cfg.tempUnit ?? '°';
  vramUnitEl.textContent = cfg.vramUnit === 'mb' ? 'MB' : 'GB';

  // Settings are not final at load — a cell bound to a sensor the catalog has not
  // enumerated yet is told its unit a moment later — so a change restates the readings
  // already on screen rather than waiting for the next one to arrive.
  render(cfg);
});

cutout.onData(d => {
  for (const n of [1, 2, 3]) {
    if (d['detail' + n] === undefined) continue;
    detail[n] = d['detail' + n];
  }

  if (d.clock !== undefined) clockMhz = d.clock;
  if (d.vram !== undefined) vramMb = d.vram;
  if (d.vramTotal !== undefined) vramCapacityMb = d.vramTotal;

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

  render(s);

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
 * Draws memory and the clock, and decides which of the two the reading row's right slot
 * holds and which drops to the hover panel.
 *
 * Driven by whether memory can actually be *read*, not by whether it is bound. A card that
 * answers nothing for VRAM should leave the tile exactly as it was rather than empty the
 * slot and take the clock away with it — which is the failure a CPU cell would otherwise
 * see on every machine, since a CPU has no VRAM to bind.
 *
 * Takes the settings rather than closing over them, because the first call comes from
 * bindSettings' own apply, before `s` has been assigned.
 */
function render(cfg) {
  const inGb = cfg.vramUnit !== 'mb';
  const used = readable(vramMb) ? scale(Number(vramMb), inGb) : null;

  const capacityMb = readable(vramCapacityMb) && Number(vramCapacityMb) > 0
    ? Number(vramCapacityMb)
    : null;

  vramRead.hidden = used === null;

  if (used !== null) {
    vramValue.textContent = CutoutKit.format(used);

    // Capacity is optional and only appears once it has actually arrived. "2.3 / —" for the
    // first second of a session is worse than "2.3" that grows a denominator.
    vramOf.hidden = capacityMb === null;
    if (capacityMb !== null) vramTotalEl.textContent = capacityText(capacityMb, inGb);
  }

  const clock = clockText(cfg);

  // The clock is in the row or in the hover panel, never in both and never in neither.
  clockEl.hidden = clock === null || used !== null;
  if (clock !== null) clockEl.textContent = clock;

  showDetails([
    used !== null && clock !== null
      ? { label: 'Clock', value: clockMhz, text: clock }
      : null,
    ...[1, 2, 3].map(n => ({
      label: cfg['detail' + n + 'Label'] || '',
      value: detail[n],
      unit: cfg['detail' + n + 'Unit'] || ''
    }))
  ]);
}

/**
 * The rule the temperature and the clock already follow, applied to memory: a part that
 * cannot report a reading says nothing rather than zero. A null is not a zero, and
 * Number(null) is — which is why the null is checked before the conversion.
 */
function readable(reading) {
  return reading !== null && reading !== undefined && !isNaN(Number(reading));
}

/** Both inputs arrive in megabytes, which is how LibreHardwareMonitor reports VRAM. */
function scale(mb, inGb) {
  return inGb ? mb / 1024 : mb;
}

/**
 * The number on the box, so "2.3 / 16 GB" reads the way the card was sold rather than
 * "2.3 / 15.9" — the same rule the memory cell follows for installed RAM. Whole only from a
 * gigabyte up, because an integrated GPU with half a gigabyte of dedicated memory would
 * otherwise be quoted a capacity of zero.
 */
function capacityText(mb, inGb) {
  const n = scale(mb, inGb);
  return n >= 1 ? n.toFixed(0) : String(Math.round(n * 10) / 10);
}

/**
 * The clock as this cell spells it, or null when there is nothing to say. A part that
 * cannot report one says nothing rather than zero, and "0 MHz" beside a running load would
 * be a lie.
 */
function clockText(cfg) {
  if (!readable(clockMhz)) return null;

  const mhz = Number(clockMhz);
  if (mhz <= 0) return null;

  return cfg.clockUnit === 'ghz'
    ? (mhz / 1000).toFixed(2) + ' GHz'
    : Math.round(mhz).toLocaleString() + ' MHz';
}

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
