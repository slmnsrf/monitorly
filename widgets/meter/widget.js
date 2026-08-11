const s = cutout.settings;
const card = document.getElementById('card');
const value = document.getElementById('value');
const fill = document.getElementById('fill');
document.getElementById('label').textContent = (s.label || cutout.instanceId).toUpperCase();
document.getElementById('unit').textContent = s.unit || '';

cutout.onData(d => {
  value.textContent = CutoutKit.format(d.value);
  const level = CutoutKit.threshold(d.value, s);
  value.className = 'value ' + level;
  fill.className = level;
  fill.style.width = (CutoutKit.fraction(d.value, s) * 100) + '%';
});
cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
