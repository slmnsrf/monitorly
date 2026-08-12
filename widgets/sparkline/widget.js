const card = document.getElementById('card');
const svg = document.getElementById('svg');
const line = document.getElementById('line');
const area = document.getElementById('area');
const value = document.getElementById('value');
const history = [];
const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit || '';
});
// Read once: resizing the ring buffer mid-flight would throw away history for no gain.
const cap = Math.max(8, s.samples || 90);

function draw() {
  const w = svg.clientWidth, h = svg.clientHeight;
  if (history.length < 2 || w === 0 || h === 0) return;
  // Scaled to observed range, not the configured one: a CPU sitting between 4% and 9%
  // would be a flat line against a 0-100 axis, which says nothing.
  let lo = Math.min.apply(null, history), hi = Math.max.apply(null, history);
  if (hi - lo < 1e-9) hi = lo + 1;
  const pad = (hi - lo) * 0.12; lo -= pad; hi += pad;
  const pts = history.map((v, i) => {
    const x = w * i / (history.length - 1);
    const y = h - ((v - lo) / (hi - lo)) * h;
    return x.toFixed(1) + ',' + y.toFixed(1);
  });
  line.setAttribute('d', 'M' + pts.join('L'));
  area.setAttribute('d', 'M' + pts.join('L') + 'L' + w + ',' + h + 'L0,' + h + 'Z');
}

cutout.onData(d => {
  const n = Number(d.value);
  if (!isNaN(n)) { history.push(n); if (history.length > cap) history.shift(); }
  value.textContent = CutoutKit.format(d.value);
  draw();
});
cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
new ResizeObserver(draw).observe(svg);
CutoutKit.interactive(card);
