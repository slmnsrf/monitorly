const card = document.getElementById('card');
const value = document.getElementById('value');
const fill = document.getElementById('fill');
const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit || '';
});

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
