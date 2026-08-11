const s = cutout.settings;
const card = document.getElementById('card');
const value = document.getElementById('value');
document.getElementById('label').textContent = (s.label || cutout.instanceId).toUpperCase();
document.getElementById('unit').textContent = s.unit || '';
cutout.onData(d => { value.textContent = CutoutKit.format(d.value); });
cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
