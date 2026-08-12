const card = document.getElementById('card');
const value = document.getElementById('value');
const of = document.getElementById('of');
const total = document.getElementById('total');

CutoutKit.bindSettings(s => {
  document.getElementById('label').textContent = (s.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = s.unit || '';
});

cutout.onData(d => {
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
