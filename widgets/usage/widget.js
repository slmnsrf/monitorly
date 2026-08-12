const card = document.getElementById('card');
const value = document.getElementById('value');
const lit = document.getElementById('lit');
const temp = document.getElementById('temp');
const tempValue = document.getElementById('tempValue');
const tempUnit = document.getElementById('tempUnit');

const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit ?? '%';
  tempUnit.textContent = cfg.tempUnit ?? '°';
});

cutout.onData(d => {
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

  if (d.temp === undefined) return;

  // A part whose temperature cannot be read — an AMD package temperature with no ring0
  // driver, say — reports nothing rather than zero, and a badge reading "0°" would be a
  // lie. No reading, no badge.
  if (d.temp === null || isNaN(Number(d.temp))) { temp.hidden = true; return; }

  const n = Number(d.temp);
  temp.hidden = false;
  tempValue.textContent = n.toFixed(0);

  const warn = s.tempWarn ?? 70;
  const critical = s.tempCritical ?? 80;
  temp.style.color = gradeColour(n, warn, critical);
  temp.classList.toggle('hot', n >= critical);
});

/**
 * Quiet below the warn threshold, then graded across the band to it, then held at
 * critical.
 *
 * Graded rather than stepped because the interesting part is the approach: a tile that
 * flips from grey to red at 80 tells you only that you are already there, while one that
 * warms through the seventies shows the climb. Mixed through the theme's own warn and
 * critical tokens so a template change carries it.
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
