const s = cutout.settings;
const card = document.getElementById('card');
document.getElementById('label').textContent = (s.label || '').toUpperCase();
cutout.onData(d => {
  if (d.value !== undefined) document.getElementById('value').textContent = d.value ?? '—';
  if (d.date !== undefined) document.getElementById('date').textContent = d.date ?? '';
});
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
