const card = document.getElementById('card');
const arc = document.getElementById('arc');
const t = document.getElementById('t');
const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
});
cutout.onData(d => {
  const f = CutoutKit.fraction(d.value, s);
  arc.setAttribute('stroke-dashoffset', (132 * (1 - f)).toFixed(1));
  const level = CutoutKit.threshold(d.value, s);
  arc.setAttribute('stroke', level ? ('var(--cutout-' + level + ')') : 'var(--cutout-accent)');
  t.textContent = CutoutKit.format(d.value) + (s.unit ? s.unit : '');
});
cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
