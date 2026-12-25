const card = document.getElementById('card');
const value = document.getElementById('value');
const of = document.getElementById('of');
const total = document.getElementById('total');
const bar = document.getElementById('bar');
const fill = document.getElementById('fill');

/*
  The last reading and the capacity it is measured against, remembered between pushes.

  Both are needed at once to draw the bar, and they do not arrive together: widgets are only
  sent inputs whose values *changed*, and a capacity is a constant — installed memory arrives
  in the first push of a session and never again. Reading `total` off the current push would
  therefore draw the bar once and then lose it a second later, on the first update that
  carried only a new `value`.
*/
let used = null;
let capacity = null;

// Secondary readings, revealed only on hover — memory speed beside a memory cell, say.
const showDetails = CutoutKit.details(card);
const detail = {};

const showTemperature = CutoutKit.temperature(card);

const s = CutoutKit.bindSettings(cfg => {
  document.getElementById('label').textContent = (cfg.label || cutout.instanceId).toUpperCase();
  document.getElementById('unit').textContent = cfg.unit || '';
});

cutout.onData(d => {
  for (const n of [1, 2, 3]) {
    if (d['detail' + n] === undefined) continue;
    detail[n] = d['detail' + n];
  }

  showDetails([1, 2, 3].map(n => ({
    label: s['detail' + n + 'Label'] || '',
    value: detail[n],
    unit: s['detail' + n + 'Unit'] || ''
  })));

  if (d.value !== undefined) {
    value.textContent = CutoutKit.format(d.value);
    used = Number(d.value);
  }

  // Capacity is optional and only appears once it has actually arrived. "16.1 / —" for
  // the first second of a session is worse than "16.1" that grows a denominator.
  if (d.total !== undefined) {
    const n = Number(d.total);

    if (d.total === null || isNaN(n)) {
      of.hidden = true;
      capacity = null;
    } else {
      of.hidden = false;
      // Capacity is a constant, so it is shown whole: "16.1 / 32 GB", never "/ 32.0".
      total.textContent = n >= 100 ? n.toFixed(0) : String(Math.round(n * 10) / 10);
      capacity = n;
    }
  }

  if (d.temp !== undefined) showTemperature(d.temp, s);

  paintBar();
});

/*
  The proportion the cell already knew and was throwing away.

  A capacity readout is the one shape that carries its own denominator: "21.2 / 32 GB" states
  a fraction and then leaves the reader to divide it, on a band that is read at a glance from
  across a room. Every other cell on a default panel draws its utilization. This one had the
  numbers to do it and did not.

  The fraction comes from `total`, never from CutoutKit.fraction. That helper reads `min` and
  `max`, which for a bound reading are filled in by the host from the address catalog -- and
  the catalog answers 0..100 for installed memory, because most things it describes are
  percentages. Trusting it would draw a 21% bar on a machine sitting at 66%: confidently
  wrong, and wrong in the direction that makes you think you have room.

  No bar at all without a capacity, which keeps every other readout -- a rate, a clock speed,
  a line of text -- exactly as it was. A bar needs something to be a fraction *of*.
*/
function paintBar() {
  if (capacity === null || !(capacity > 0) || used === null || isNaN(used)) {
    bar.hidden = true;
    return;
  }

  bar.hidden = false;
  fill.style.width = Math.max(0, Math.min(1, used / capacity)) * 100 + '%';

  // Colour is opt-in, and stays off unless the cell sets warnAbove/criticalAbove -- in the
  // reading's own unit, as the meter widget reads them. Memory sitting at two thirds is
  // ordinary, and a band that shouts about ordinary is a band people stop looking at.
  fill.className = CutoutKit.threshold(used, s);
}

cutout.onStale(x => card.classList.toggle('stale', !!x.value));
cutout.onThemeChange(CutoutKit.applyTheme);
CutoutKit.interactive(card);
