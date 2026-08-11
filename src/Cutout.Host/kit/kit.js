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
    card.addEventListener('mouseenter', () => card.classList.add('hot'));
    card.addEventListener('mouseleave', () => card.classList.remove('hot', 'press'));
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

  /** Applies the host's theme tokens as CSS custom properties. */
  Cutout.applyTheme = function (theme) {
    if (!theme) return;
    const root = document.documentElement.style;
    const map = {
      ink: '--cutout-ink', inkDim: '--cutout-ink-dim', surface: '--cutout-surface',
      edge: '--cutout-edge', accent: '--cutout-accent', ok: '--cutout-ok',
      warn: '--cutout-warn', critical: '--cutout-critical'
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
