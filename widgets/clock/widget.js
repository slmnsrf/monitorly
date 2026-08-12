const card = document.getElementById('card');
CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || '').toUpperCase();
});
cutout.onData(d => {
  if (d.value !== undefined) document.getElementById('value').textContent = d.value ?? '—';
  if (d.date !== undefined) document.getElementById('date').textContent = d.date ?? '';
});
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
