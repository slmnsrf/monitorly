const s = cutout.settings;
const card = document.getElementById('card');
const value = document.getElementById('value');
if (s.size) value.style.fontSize = s.size + 'px';
document.getElementById('label').textContent = (s.label || cutout.instanceId).toUpperCase();
cutout.onData(d => { value.textContent = d.value == null ? '—' : String(d.value); });
cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
