const card = document.getElementById('card');
const value = document.getElementById('value');
const of = document.getElementById('of');
const total = document.getElementById('total');

// Secondary readings, revealed only on hover — memory speed beside a memory cell, say.
const showDetails = CutoutKit.details(card);
const detail = {};

const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit || '';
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

  if (d.value !== undefined) value.textContent = CutoutKit.format(d.value);

  // Capacity is optional and only appears once it has actually arrived. "16.1 / —" for
  // the first second of a session is worse than "16.1" that grows a denominator.
  if (d.total === undefined) return;

  const n = Number(d.total);
  if (d.total === null || isNaN(n)) { of.hidden = true; return; }

  of.hidden = false;
  // Capacity is a constant, so it is shown whole: "16.1 / 32 GB", never "/ 32.0".
  total.textContent = n >= 100 ? n.toFixed(0) : String(Math.round(n * 10) / 10);
});

cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
