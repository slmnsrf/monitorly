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

  const sunTrack  = document.getElementById('sunTrack');
  const moonTrack = document.getElementById('moonTrack');
  const moonBody  = document.getElementById('moonBody');
  const moonLit   = document.getElementById('moonLit');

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

  // <celestial> ---------------------------------------------------------------------
  //
  // Where the sun and the moon are. Nothing below touches the DOM or reads anything
  // outside its own arguments, which is what makes a whole year of sunsets and a whole
  // lunation checkable in a second without a browser anywhere near it.

  const DAY_MS = 86400000;

  /**
   * How long a body takes to fade in above the horizon, or out below it.
   *
   * Wall clock rather than a fraction of the day, so dusk is the same twenty-five minutes
   * in December as in June. The real thing is not, quite — twilight is longer in winter and
   * much longer near the poles — but a fraction would make a short winter day's sunset a
   * quarter of the length of a summer one, which is the more visible error by far.
   */
  const LINGER_MS = 25 * 60000;

  /**
   * And how far either side of a crossing the light is still warm: a golden hour, because
   * that is roughly what it is called and roughly how long it lasts.
   *
   * Forty-five minutes was the first attempt and it was visibly wrong on the real band —
   * half an hour before sunset the card was still drawing a flat noon sun on a blue sky,
   * which is not what was outside the window at the time.
   */
  const WARM_MS = 60 * 60000;

  /**
   * One of Open-Meteo's time values, as an instant that can be compared with the others.
   *
   * With timezone=auto the strings carry the location's own wall clock and no offset at
   * all — "2026-08-12T20:07" — and Date.parse would read that as the *viewer's* local time,
   * which is right only when the two zones happen to agree. Anyone watching the weather
   * somewhere they are not would get sunset in the wrong hour. So the wall clock is read as
   * if it were UTC and `now` is shifted by the location's offset to match: both sides then
   * live in the same invented frame, and every comparison between them is exact.
   *
   * A number, or a string of digits, means timeformat=unixtime — a real instant, moved into
   * the same frame by adding the offset to it.
   */
  function instant(value, offsetMs) {
    if (value == null || value === '') return null;

    if (typeof value === 'number')
      return isFinite(value) ? value * 1000 + offsetMs : null;

    const text = String(value).trim();
    if (/^\d+$/.test(text)) return Number(text) * 1000 + offsetMs;

    const m = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})/.exec(text);
    return m ? Date.UTC(+m[1], +m[2] - 1, +m[3], +m[4], +m[5]) : null;
  }

  /** How far `now` is through a span, never leaving 0..1. */
  function span(now, from, to) {
    const length = to - from;
    return length > 0 ? Math.max(0, Math.min(1, (now - from) / length)) : 0;
  }

  /**
   * One body's progress across the span it crosses, and how much of it is showing.
   *
   * `t` is 0 at the horizon it rises from and 1 at the one it sets behind, and it is
   * deliberately allowed past 1: sin(pi t) turns negative there, which puts the body below
   * the horizon by itself, with no special case anywhere for having set.
   */
  function body(now, from, to) {
    const length = to - from;
    if (!(length > 0)) return { visible: 0, t: 0, alt: 0 };

    const since = now - from;      // above the near horizon
    const past  = now - to;        // and below the far one

    const visible = (since < 0 || past > LINGER_MS) ? 0 : Math.max(0, Math.min(
      Math.min(1, since / LINGER_MS),
      past <= 0 ? 1 : 1 - past / LINGER_MS));

    const t = since / length;
    return { visible, t, alt: Math.sin(Math.PI * t) };
  }

  /**
   * The state of the sky: which half of the day it is, where each body is, how warm the
   * light is. Every instant is in the frame `instant` produces.
   *
   * Null when there is nothing usable to work from — which is the caller's cue to fall back
   * to is_day rather than to draw nothing.
   */
  function sky(now, rise, set, nextRise) {
    if (rise == null || set == null) return null;

    /*
      Rolling a stale block forward.

      The daily block is keyed by the location's own date and polled every ten minutes, so a
      poll that straddled local midnight leaves yesterday's pair sitting here, and a source
      that stopped answering leaves whatever it stopped on. What the block describes is one
      day and the night after it, so it runs out at the sunrise that ends that night — the
      one the response supplied where it did, and a day on from this one where it did not.

      Each step is anchored on that end rather than on a flat twenty-four hours, and the
      difference is not pedantry: those two are about a minute apart, and stepping by the
      flat day started the new day a minute before the night being drawn had finished. The
      horizon glow jumped across the gap. Anchored on the block's own end, the day begins at
      the exact instant the night ends and there is nothing to jump.

      Repeated, because a source that died last week should still draw a plausible sky, and
      guarded, because a loop that runs once a minute forever is not the place to trust
      arithmetic to terminate.
    */
    let blockEnd = (nextRise != null && nextRise > set) ? nextRise : rise + DAY_MS;

    for (let guard = 0; now >= blockEnd && guard < 800; guard++) {
      const shift = blockEnd - rise;
      if (shift <= 0) break;

      rise = blockEnd;
      set += shift;
      nextRise = null;              // the day after tomorrow is not in the response
      blockEnd = rise + DAY_MS;
    }

    const dayLength = set - rise;

    // Midnight sun arrives as a sunrise at 00:00 and a sunset at 00:00 the following day —
    // a twenty-four hour day, which everything below treats as an ordinary long one. Polar
    // night arrives as a day of no length, which it cannot: every fraction here divides by
    // it. Give that a night that lasts all day and let the moon cross it.
    if (!(dayLength > 0)) {
      const t = ((((now - rise) % DAY_MS) + DAY_MS) % DAY_MS) / DAY_MS;
      return {
        daylight: false,
        sun: { visible: 0, t: 1, alt: -1 },
        moon: { visible: 1, t: t, alt: Math.sin(Math.PI * t) },
        warm: 0,
        glow: 0.5
      };
    }

    // The response begins with today, so yesterday is today minus a day — wrong by the
    // minute or two the day has lengthened since, which is a pixel at this size.
    const prevRise = rise - DAY_MS;
    const prevSet = set - DAY_MS;
    const nextR = (nextRise != null && nextRise > set) ? nextRise : rise + DAY_MS;

    // Each body owns the span it crosses and keeps going a little past the far end of it,
    // which is what makes the sun sink after sunset instead of being switched off at the
    // horizon, and leaves the moon still setting for a while after dawn.
    const sun = now < rise ? body(now, prevRise, prevSet) : body(now, rise, set);
    const moon = now < set ? body(now, prevSet, rise) : body(now, set, nextR);

    // The warmth is about how close the sun is to *a* crossing, not about which span we are
    // in. The last of the light after sunset and the first of it before sunrise are the
    // same colour, because they are the same event seen from either side of it.
    let nearest = Infinity;
    for (const crossing of [prevSet, rise, set, nextR])
      nearest = Math.min(nearest, Math.abs(now - crossing));

    // Eased rather than linear. Linear spent most of the golden hour looking like nothing
    // at all and then arrived in a rush over the last few minutes; a quarter sine is more
    // than half warm by halfway through, which is much closer to what the light does, and
    // it still reaches exactly 1 at the crossing and exactly 0 at the far end.
    const warm = nearest >= WARM_MS ? 0 : Math.sin((Math.PI / 2) * (1 - nearest / WARM_MS));

    const daylight = now >= rise && now < set;

    /*
      Where on the horizon the light is coming from, on the same 0-to-1 the bodies run on.

      This deliberately is *not* the sun's own position, which is what it was at first and
      which was wrong in a way no evening ever shows. Before dawn the sun's span is
      yesterday's, so its t is above 1 and its x is hard right — a dawn glow in the west —
      and then at the moment of sunrise the span changes and x drops from 90% to 50% in a
      single tick, with the warmth at full strength and a gradient's centre being one of the
      few things here that does not transition. A bright band of light jumping the width of
      the cell, every morning, at the exact moment someone glancing at a sunrise would look.

      Tracking the sun by day and sliding back from the western horizon to the eastern one
      across the night is continuous at both crossings by construction: the day ends at 1
      where the night begins at 1, and the night ends at 0 where the day begins at 0. The
      sun goes under the tile and comes back round, which is also what it does.
    */
    const glow = daylight
      ? span(now, rise, set)
      : 1 - (now < rise ? span(now, prevSet, rise) : span(now, set, nextR));

    return { daylight, sun, moon, warm, glow };
  }

  const SYNODIC_MS = 29.530588853 * DAY_MS;
  const KNOWN_NEW_MOON = Date.UTC(2000, 0, 6, 18, 14);   // 6 January 2000, 18:14 UT

  /**
   * How far the moon is through its current cycle: 0 at new, 0.25 at the first quarter,
   * 0.5 at full, 0.75 at the last.
   *
   * A mean synodic month counted from a known new moon. The moon does not keep to a mean
   * month — its orbit is elliptical and the sun perturbs it — so this leads or lags the
   * truth by an amount that itself cycles. Measured against the hundred phase events the
   * US Naval Observatory publishes for 2025 and 2026, it is out by 8.6 hours on average
   * and by 22.5 hours at worst, which puts the illuminated fraction within about ten
   * percentage points and never mistakes one phase for another: at all hundred of those
   * events the shape drawn was the right shape.
   *
   * That is the right trade for a disc forty pixels across, where ten points of
   * illumination is under a pixel of terminator. It would be useless for anything that
   * cares about the exact instant — an eclipse, say, or a tide.
   */
  function moonPhase(utcNow) {
    const age = ((utcNow - KNOWN_NEW_MOON) / SYNODIC_MS) % 1;
    return age < 0 ? age + 1 : age;
  }

  /** The fraction of the disc that is lit: 0 at new, 1 at full. */
  function illuminated(phase) {
    return (1 - Math.cos(2 * Math.PI * phase)) / 2;
  }

  /**
   * The lit part of the disc, as a path.
   *
   * Two arcs that share their endpoints at the poles. The first is the disc's own limb. The
   * second is the terminator: a half ellipse as wide as the cosine of the phase, which
   * collapses to a straight edge at the quarters and opens back out to a full semicircle at
   * new and at full. Its sweep flips once more than half the disc is lit, and that flip is
   * the whole difference between a crescent and a gibbous.
   *
   * Always drawn waxing, lit on the right. Waning is the same shape mirrored, and so is the
   * southern hemisphere, so the caller composes those two as one flip rather than as four
   * separate cases.
   */
  function moonPath(phase, cx, cy, r) {
    const rx = Math.abs(Math.cos(2 * Math.PI * phase)) * r;
    const sweep = illuminated(phase) > 0.5 ? 1 : 0;

    return `M ${cx} ${cy - r}` +
           ` A ${r} ${r} 0 0 1 ${cx} ${cy + r}` +
           ` A ${rx.toFixed(3)} ${r} 0 0 ${sweep} ${cx} ${cy - r} Z`;
  }
  // </celestial> --------------------------------------------------------------------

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

  /*
    The arc, in fractions of the cell.

    x stays right of centre because the readings are left-aligned over this scene: a sun
    that crossed them would make the temperature unreadable for a few hours every afternoon.
    That costs nothing, because the height is what carries the time of day — the horizontal
    sweep is only there so that two moments at the same altitude, one in the morning and one
    in the afternoon, are not the same picture.
  */
  const ARC = { x0: 0.50, x1: 0.86, horizon: 0.76, apex: 0.22 };

  /** Puts one body on its track. */
  function place(track, at) {
    const x = ARC.x0 + (ARC.x1 - ARC.x0) * Math.max(0, Math.min(1.1, at.t));
    const y = ARC.horizon - (ARC.horizon - ARC.apex) * at.alt;

    track.style.setProperty('--x', (x * 100).toFixed(2) + '%');
    track.style.setProperty('--y', (y * 100).toFixed(2) + '%');
    track.style.setProperty('--o', at.visible.toFixed(3));

    // Whether this body is up at all, so the stylesheet can stop animating one that is
    // not. The sun's rays turned and its glow breathed all night otherwise, at whatever a
    // compositor costs, on a card that is on screen permanently.
    track.dataset.up = at.visible > 0.01 ? '1' : '0';
  }

  function drawMoon(utcNow) {
    const phase = moonPhase(utcNow);
    moonLit.setAttribute('d', moonPath(phase, 24, 24, 10));

    /*
      Which limb is lit.

      North of the equator a waxing moon is lit on its right and a waning one on its left;
      south of it the other way round, being the same moon seen upside down. That is the
      whole of the orientation worth claiming here, and it is the half of it that is
      actually wrong half the time if you guess.

      The twelve degree tilt is fixed, and deliberately not computed. A real crescent leans,
      because the bright limb points at the sun — but the moon's position on this card is
      the night's progress rather than the moon's real place in the sky, so a lean derived
      from it would be arithmetic dressed up as astronomy. Twelve degrees is right far more
      often than vertical is, and on a gibbous or a full disc it does not show at all.
    */
    const mirrored = (phase > 0.5) !== (state.lat != null && Number(state.lat) < 0);

    moonBody.setAttribute('transform',
      (mirrored ? 'translate(48 0) scale(-1 1) ' : '') + 'rotate(12 24 24)');
  }

  /**
   * The sky, if the source can say when the sun rises and sets.
   *
   * Returns false when it cannot, and the caller falls back. Stale values still count as
   * usable: sunrise and is_day come from the same source, so a stale sunrise means a stale
   * is_day too, and yesterday's sunrise slid forward a day is nearer the truth than either.
   */
  function trackSky() {
    // Without the location's offset, the viewer's own. Right whenever the machine and the
    // weather are in the same zone, which is the common case and the only one a config too
    // old to carry an offset can have been written for.
    const offsetMs = 1000 * (state.utcOffset != null && isFinite(Number(state.utcOffset))
      ? Number(state.utcOffset)
      : -new Date().getTimezoneOffset() * 60);

    const utcNow = Date.now();
    const now = sky(
      utcNow + offsetMs,
      instant(state.sunrise, offsetMs),
      instant(state.sunset, offsetMs),
      instant(state.sunriseNext, offsetMs));

    if (!now) return false;

    card.dataset.track = '1';
    card.dataset.day = now.daylight ? '1' : '0';

    place(sunTrack, now.sun);
    place(moonTrack, now.moon);

    const glowX = ARC.x0 + (ARC.x1 - ARC.x0) * now.glow;
    card.style.setProperty('--sun-x', (glowX * 100).toFixed(2) + '%');
    card.style.setProperty('--warm', now.warm.toFixed(3));
    return true;
  }

  /**
   * The sky this widget drew before any of the above existed.
   *
   * Reached by a config written before the source knew to ask for sunrise, by a weather
   * source of someone's own that cannot supply one, and by anything unparseable. The body
   * sits where it always sat and is_day decides which one it is. The one thing this must
   * never do is leave the card empty.
   */
  function untrackedSky() {
    card.dataset.track = '0';

    // A missing is_day is far more likely to be a config that never bound it than genuine
    // midnight, and a permanently dark card looks broken.
    const day = state.isDay == null || Number(state.isDay) === 1;
    card.dataset.day = day ? '1' : '0';

    place(sunTrack, { t: 0.55, alt: 0.85, visible: day ? 1 : 0 });
    place(moonTrack, { t: 0.55, alt: 0.85, visible: day ? 0 : 1 });
    card.style.setProperty('--warm', '0');
  }

  function render() {
    const { cond, text } = scene(state.code);
    card.dataset.cond = cond;

    drawMoon(Date.now());
    if (!trackSky()) untrackedSky();

    elCond.textContent = text;
    elTemp.textContent = state.value == null ? '—' : CutoutKit.format(state.value);
    elDet.textContent = detailText();
  }

  /*
    A minute is as often as any of this needs recomputing.

    Over a fourteen-hour day the sun crosses a third of the cell, which on a 260px tile is
    about a tenth of a pixel a minute — so the step is well below anything anyone could see,
    and the transition on the track covers even that. The only moment it matters at all is
    the fade across the horizon, and twenty-five minutes of it in one-minute steps is
    twenty-five imperceptible ones.
  */
  setInterval(render, 60000);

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

  /*
    Place once more against a laid-out card, then reveal.

    The first render happens before the browser has sized anything, and the sky's container
    units read wrong until it has — see the .settled note in the stylesheet. Rendering again
    a beat later costs nothing and is the difference between a sun that fades up where it
    belongs and one that slides there from the wrong side of the card while the user
    watches.
  */
  setTimeout(() => {
    render();
    card.classList.add('settled');
  }, 250);
})();
