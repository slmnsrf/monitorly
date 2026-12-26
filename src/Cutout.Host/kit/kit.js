/*
  Shared helpers for the bundled widgets.

  Deliberately small. Everything here is convenience over the `cutout` runtime the host
  injects; nothing in it is security-relevant, because every capability it touches is
  re-checked host-side. A widget that skips this file entirely works exactly the same.
*/
(function () {
  const Cutout = {};

  /**
   * Wires the hover/press classes and a click handler onto the widget's card, and reports
   * the card's rect so the host makes the band hit-testable over it.
   *
   * Reporting layout is what makes a widget interactive at all: the host keeps the overlay
   * click-through everywhere it has not been told a widget lives, so clicks aimed at the
   * desktop pass through the gaps.
   */
  Cutout.interactive = function (card, onClick) {
    // Hover is held for a minimum dwell rather than dropped the instant a leave arrives.
    //
    // The host has no child window, so the pointer's whereabouts reach a widget only as
    // messages the overlay chooses to forward, and it forwards a leave whenever its
    // hit-test rects go stale for a tick. With the pointer sitting still on the tile that
    // is a lie — nothing left, the host merely stopped being sure. Dropping the hover
    // state on it makes a tile collapse under a motionless cursor.
    //
    // So a leave schedules the drop instead of performing it, and any pointer activity
    // inside the dwell cancels it. A real departure still lands, three seconds later,
    // which nobody notices; a spurious one is absorbed entirely.
    const DWELL_MS = 3000;
    let dropTimer = null;

    const hold = () => {
      clearTimeout(dropTimer);
      dropTimer = null;
      if (!card.classList.contains('hot')) cutout.log('hover: enter');
      card.classList.add('hot');
    };

    card.addEventListener('mouseenter', hold);
    card.addEventListener('mousemove', hold);

    card.addEventListener('mouseleave', () => {
      card.classList.remove('press');
      clearTimeout(dropTimer);
      cutout.log('hover: leave received, dropping in ' + DWELL_MS + 'ms');
      dropTimer = setTimeout(() => {
        cutout.log('hover: dwell expired, dropping');
        card.classList.remove('hot');
      }, DWELL_MS);
    });

    // Instrumentation for a hover that ends with the pointer still on the tile.
    //
    // The dwell above absorbs a spurious leave, and the symptom survives it — so the
    // state is being lost by some route other than a leave message. This says, once per
    // transition, which route: a leave that was honoured, a dwell that expired, or `hot`
    // vanishing with neither, which would mean the frame itself was rebuilt.
    let wasHot = false;
    setInterval(() => {
      const isHot = card.classList.contains('hot');
      if (isHot === wasHot) return;
      wasHot = isHot;
      if (!isHot && dropTimer === null) cutout.log('hover: hot lost with no leave and no dwell');
    }, 250);

    card.addEventListener('mousedown', () => card.classList.add('press'));
    card.addEventListener('mouseup', () => card.classList.remove('press'));
    if (onClick) card.addEventListener('click', onClick);

    const report = () => {
      const r = card.getBoundingClientRect();
      cutout.reportLayout([{ x: r.x, y: r.y, width: r.width, height: r.height }]);
    };

    new ResizeObserver(report).observe(document.body);
    report();
  };

  /**
   * Runs `apply` against the widget's settings now and again whenever the host pushes a
   * new set, and returns the settings object it keeps up to date.
   *
   * Settings are not final at load. A widget bound to a sensor the catalog has not
   * enumerated yet starts with nothing but its address, and the host fills in the
   * label, unit and range once the provider reports them — reading `cutout.settings`
   * once would leave that widget showing its raw address forever.
   *
   * The returned object keeps its identity across pushes, so closures that captured it
   * (threshold and range reads, typically) see the new values without rewiring.
   */
  Cutout.bindSettings = function (apply) {
    const s = cutout.settings || {};
    apply(s);
    cutout.onSettingsChange(function (next) {
      // Replaced rather than merged: a setting the user cleared has to actually clear.
      for (const key in s) delete s[key];
      Object.assign(s, next || {});
      apply(s);
    });
    return s;
  };

  /**
   * A panel of secondary readings that fades in while the pointer is over the tile.
   *
   * Returns a function taking `[{ label, value, unit }]`. Rows whose value has not
   * arrived are dropped rather than shown as a dash, and a call with nothing left hides
   * the panel entirely — a part with no readable fan should show no fan row on hover, not
   * an empty labelled space.
   *
   * A row may also carry `text`, already formatted, for a reading the widget spells its own
   * way — a clock the cell wants in GHz, which this would otherwise render as "1.9". The
   * value still decides whether the row appears at all, so a reading that has not arrived
   * is dropped whether or not the caller could have formatted it.
   *
   * Built as elements rather than assigned through innerHTML: the labels come from the
   * user's own config, and config is not markup.
   */
  Cutout.details = function (card) {
    const panel = document.createElement('div');
    panel.className = 'cutout-details';
    panel.hidden = true;
    card.appendChild(panel);

    return function (rows) {
      const live = (rows || []).filter(r =>
        r && r.value !== null && r.value !== undefined && !isNaN(Number(r.value)));

      panel.hidden = live.length === 0;

      // Marks the card so its resting content knows to step aside on hover. A tile with no
      // second tier keeps its reading visible under the pointer, as it always did.
      card.classList.toggle('has-details', live.length > 0);
      panel.replaceChildren();

      for (const row of live) {
        const line = document.createElement('div');
        line.className = 'cutout-detail';

        const label = document.createElement('b');
        label.textContent = String(row.label || '').toUpperCase();

        const value = document.createElement('span');
        value.textContent = (row.text !== null && row.text !== undefined)
          ? String(row.text)
          : Cutout.format(row.value) + (row.unit ? ' ' + row.unit : '');

        line.append(label, value);
        panel.appendChild(line);
      }
    };
  };

  /**
   * Draws a part's temperature into the card's `.temp-read`, coloured by how hot it is.
   *
   * Returns a function taking the reading and the widget's settings, whose `tempWarn` and
   * `tempCritical` say where the colour starts and where it is fully red.
   */
  Cutout.temperature = function (card) {
    const read = card.querySelector('.temp-read');
    const value = read.querySelector('.temp');
    const unit = read.querySelector('.deg');

    return function (reading, settings) {
      // A part whose temperature cannot be read — an AMD package temperature with no ring0
      // driver, say — reports nothing rather than zero, and a tile reading "0°" would be a
      // lie. No reading, no number.
      if (reading === null || isNaN(Number(reading))) { read.hidden = true; return; }

      const n = Number(reading);
      read.hidden = false;
      value.textContent = n.toFixed(0);

      const warn = settings.tempWarn ?? 70;
      const critical = settings.tempCritical ?? 80;

      const colour = gradeColour(n, warn, critical);
      value.style.color = colour;
      unit.style.color = colour;
      // Never 'hot': the kit owns that class for "the pointer is over this card", and
      // reusing it here meant every temperature push below the threshold stripped the
      // hover state off the tile a second after the pointer arrived.
      card.classList.toggle('temp-critical', n >= critical);
    };
  };

  /**
   * The colour is the gauge: quiet below the warn threshold, yellow at it, red at critical,
   * and mixed across the degrees between.
   *
   * Graded rather than stepped because the interesting part is the approach. A tile that
   * flips from grey to red at eighty tells you only that you are already there, while one
   * that warms through the seventies shows the climb — which is the difference between
   * noticing a cooling problem and being told about it. Mixed through the theme's own warn
   * and critical tokens, so switching template carries it.
   */
  function gradeColour(n, warn, critical) {
    if (n < warn) return 'var(--cutout-ink-dim)';
    if (n >= critical) return 'var(--cutout-critical)';

    const t = (n - warn) / Math.max(1e-6, critical - warn);
    return `color-mix(in oklab, var(--cutout-critical) ${Math.round(t * 100)}%, var(--cutout-warn))`;
  }

  /** Applies the host's theme tokens as CSS custom properties. */
  Cutout.applyTheme = function (theme) {
    if (!theme) return;
    const root = document.documentElement.style;
    const map = {
      background: '--cutout-bg',
      ink: '--cutout-ink', inkDim: '--cutout-ink-dim', surface: '--cutout-surface',
      edge: '--cutout-edge', accent: '--cutout-accent', ok: '--cutout-ok',
      warn: '--cutout-warn', critical: '--cutout-critical',
      accentInk: '--cutout-accent-ink', meterTrack: '--cutout-track',
      valueWeight: '--cutout-value-weight'
    };
    for (const key in map) if (theme[key]) root.setProperty(map[key], theme[key]);
  };

  /**
   * Formats a number the way the native renderer does: stable digit counts, no floating
   * point noise, thousands grouped above 999.
   */
  Cutout.format = function (value) {
    if (value === null || value === undefined) return '—';
    const n = Number(value);
    if (isNaN(n)) return String(value);
    if (Math.abs(n) >= 1000) return n.toLocaleString(undefined, { maximumFractionDigits: 0 });
    if (Math.abs(n) >= 100) return n.toFixed(0);
    return n.toFixed(1);
  };

  /** Returns 'critical' | 'warn' | '' for a value against the widget's thresholds. */
  Cutout.threshold = function (value, settings) {
    const n = Number(value);
    if (isNaN(n)) return '';
    if (settings.criticalAbove != null && n >= settings.criticalAbove) return 'critical';
    if (settings.warnAbove != null && n >= settings.warnAbove) return 'warn';
    return '';
  };

  /** Fraction 0..1 of a value across the widget's configured range. */
  Cutout.fraction = function (value, settings) {
    const n = Number(value);
    if (isNaN(n)) return 0;
    const min = settings.min != null ? settings.min : 0;
    const max = settings.max != null ? settings.max : 100;
    if (max <= min) return 0;
    return Math.max(0, Math.min(1, (n - min) / (max - min)));
  };

  window.CutoutKit = Cutout;
})();
