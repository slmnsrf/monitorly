/*
  Weather widget.

  The host polls Open-Meteo through the http provider and pushes the values in; the widget
  never makes a request. It could not if it wanted to — every widget runs under
  `connect-src 'none'`, so fetch, XHR, EventSource and WebSocket are all dead. That is the
  design: a widget renders, the host talks to the network, and a third-party widget cannot
  quietly phone home.
*/
(() => {
  const card   = document.getElementById('card');
  const elTemp = document.getElementById('temp');
  const elUnit = document.getElementById('unit');
  const elCond = document.getElementById('cond');
  const elLbl  = document.getElementById('label');
  const elDet  = document.getElementById('detail');

  const s = cutout.settings || {};
  const state = {};

  elLbl.textContent = s.label ?? 'Weather';
  elUnit.textContent = s.unit ?? '°C';
  if (s.animate === false) card.classList.add('still');

  /*
    WMO 4677 weather codes, as Open-Meteo documents them, collapsed onto the six scenes the
    sky can draw. Ranges rather than a lookup of every code: the standard leaves gaps and
    adds codes, and an unrecognised code should land somewhere sensible instead of blank.
  */
  function scene(code) {
    if (code == null || isNaN(code)) return { cond: 'clear', text: '' };
    const c = Number(code);

    if (c === 0)              return { cond: 'clear',  text: 'Clear' };
    if (c === 1)              return { cond: 'clear',  text: 'Mainly clear' };
    if (c === 2)              return { cond: 'partly', text: 'Partly cloudy' };
    if (c === 3)              return { cond: 'cloudy', text: 'Overcast' };
    if (c === 45 || c === 48) return { cond: 'fog',    text: c === 48 ? 'Rime fog' : 'Fog' };

    if (c >= 51 && c <= 57)   return { cond: 'rain',   text: c >= 56 ? 'Freezing drizzle' : 'Drizzle' };
    if (c >= 61 && c <= 67)   return { cond: 'rain',   text: c >= 66 ? 'Freezing rain'
                                                            : c === 65 ? 'Heavy rain'
                                                            : c === 63 ? 'Rain' : 'Light rain' };
    if (c >= 71 && c <= 77)   return { cond: 'snow',   text: c === 75 ? 'Heavy snow'
                                                            : c === 77 ? 'Snow grains' : 'Snow' };
    if (c >= 80 && c <= 82)   return { cond: 'rain',   text: c === 82 ? 'Violent showers' : 'Showers' };
    if (c === 85 || c === 86) return { cond: 'snow',   text: 'Snow showers' };
    if (c >= 95)              return { cond: 'storm',  text: c === 95 ? 'Thunderstorm' : 'Storm, hail' };

    return { cond: 'cloudy', text: '' };
  }

  const round = (v) => (v == null || isNaN(v)) ? null : Math.round(Number(v));

  function detailText() {
    switch (s.detail ?? 'feels') {
      case 'none':     return '';
      case 'wind':     return state.wind     != null ? `wind ${round(state.wind)} km/h` : '';
      case 'humidity': return state.humidity != null ? `${round(state.humidity)}% humidity` : '';
      case 'range':
        return (state.high != null && state.low != null)
          ? `${round(state.high)}° / ${round(state.low)}°` : '';
      default:
        // "Feels like" is only worth the space when it disagrees with the reading.
        if (state.feels == null || state.value == null) return '';
        return round(state.feels) === round(state.value)
          ? '' : `feels ${round(state.feels)}°`;
    }
  }

  function render() {
    const { cond, text } = scene(state.code);
    card.dataset.cond = cond;

    // Default to day. A missing is_day is far more likely to be a config that never bound
    // it than genuine midnight, and a permanently dark card looks broken.
    card.dataset.day = (state.isDay == null || Number(state.isDay) === 1) ? '1' : '0';

    elCond.textContent = text;
    elTemp.textContent = state.value == null ? '—' : CutoutKit.format(state.value);
    elDet.textContent = detailText();
  }

  /*
    Values arrive keyed by the input name declared in the manifest, so one push can carry
    the temperature, the code and everything else together. Merged rather than replaced:
    the daily high and low come from a different part of the response and may not change on
    a tick when the temperature does.
  */
  cutout.onData((values) => {
    if (values && typeof values === 'object' && !Array.isArray(values)) {
      Object.assign(state, values);
    } else {
      state.value = values;   // a widget bound to a single address still works
    }
    render();
  });

  cutout.onStale((stale) => {
    const anyStale = stale && typeof stale === 'object'
      ? Object.values(stale).some(Boolean)
      : Boolean(stale);
    card.classList.toggle('stale', anyStale);
  });

  cutout.onSettingsChange((next) => {
    Object.assign(s, next || {});
    elLbl.textContent = s.label ?? 'Weather';
    elUnit.textContent = s.unit ?? '°C';
    card.classList.toggle('still', s.animate === false);
    render();
  });

  cutout.onThemeChange((theme) => {
    CutoutKit.applyTheme(theme);
    card.dataset.dark = darkBand(theme) ? '1' : '0';
  });

  /**
   * Whether the band around this cell is dark, judged from the template's own ink.
   *
   * There is no "is this theme dark" flag to read, and there does not need to be — ink is
   * chosen to be legible on the surface it sits on, so light ink means a dark band. That
   * holds for a template nobody has written yet, which a list of known dark template ids
   * would not.
   */
  function darkBand(theme) {
    const ink = parse(theme && theme.ink);
    if (!ink) return true;   // the band is dark unless something says otherwise

    // Rec. 709 luma, near enough for a light-or-dark question.
    return (0.2126 * ink[0] + 0.7152 * ink[1] + 0.0722 * ink[2]) > 140;
  }

  /** '#rrggbb', '#rgb' or a css rgb()/rgba() to [r,g,b]. Null for anything else. */
  function parse(value) {
    if (!value) return null;

    const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(value.trim());
    if (hex) {
      const h = hex[1].length === 3 ? hex[1].replace(/./g, (c) => c + c) : hex[1];
      const n = parseInt(h, 16);
      return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
    }

    const parts = /^rgba?\(([^)]+)\)$/i.exec(value.trim());
    if (!parts) return null;

    const n = parts[1].split(',').map((p) => parseFloat(p));
    return n.length >= 3 && n.every((v) => !isNaN(v)) ? [n[0], n[1], n[2]] : null;
  }

  // Clickable, so the host's contextual menu and any bound action are reachable. The kit
  // reports the card's rect, which is what makes the band hit-testable here at all.
  CutoutKit.interactive(card);

  render();
})();
