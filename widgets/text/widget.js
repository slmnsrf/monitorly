const card = document.getElementById('card');
const value = document.getElementById('value');
CutoutKit.bindSettings(cfg => {
  value.style.fontSize = cfg.size ? cfg.size + 'px' : '';
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
});
cutout.onData(d => { value.textContent = d.value == null ? '—' : String(d.value); });
cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
