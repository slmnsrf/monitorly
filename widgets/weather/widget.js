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
  const elTime = document.getElementById('time');
  const elMer  = document.getElementById('meridiem');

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

  /*
    The changeover, in three movements.

    The first version had the sun and the moon each linger twenty-five minutes at their own
    horizon, overlapping for the whole of it, with the palette dissolving somewhere in the
    middle — so at any moment near sunset there were two bodies in the sky, an hour of
    orange, and no instant you could point at and say *that* is when the day ended. Slow and
    indistinct, which is exactly what it looked like.

    It is one piece of theatre now, and it is sequential:

      exit    the sun, already at the horizon, sinks below it and goes out with the light
      dark    nothing in the sky but stars, and the card at its deepest
      entry   the moon rises out of the same horizon the sun left by, and fades up as it comes

    Sunrise is the same three movements played backwards: the moon sets, the dark holds, the
    sun climbs out of the horizon the moon went down at.

    The durations are wall clock and short. Three minutes for the whole thing is long enough
    that each movement reads as a movement rather than a cut, and short enough that the card
    is not mid-gesture for a quarter of an hour. The exit is the quicker half deliberately —
    a departure is abrupt and an arrival is not.

    Nothing here may be zero: every one of them is a divisor below.
  */
  const EXIT_MS  = 70000;
  const DARK_MS  = 35000;
  const ENTRY_MS = 85000;
  const EVENT_MS = EXIT_MS + DARK_MS + ENTRY_MS;

  /**
   * How far below the horizon a body goes before it is out of sight, on the same scale as
   * <c>alt</c>: 1 is the top of the arc.
   *
   * Sized so the orb is clear of the bottom of the widest cell this band takes, which is
   * about 0.9. It matters less than it looks, because the fade reaches zero at the same
   * moment — but a body that were still faintly visible while parked just under the edge
   * would sit there for the whole dark beat, which is the one thing the beat cannot have.
   */
  const DIP = 0.95;

  /**
   * How long before a crossing the light starts to warm: a golden hour, because that is
   * roughly what it is called and roughly how long it lasts.
   *
   * One-sided now, and that is the point. It used to be symmetric, so the sky was still
   * fifty-eight minutes' worth of orange a minute after the sun had gone — there was no
   * darkness for the moon to rise into, because full-strength dusk was still being painted
   * over everything. The hour of warming *towards* the crossing is kept exactly as it was:
   * it is what makes an approaching sunset noticeable at all. What happens after the sun
   * touches the horizon is now the sun's own business, and it takes the light down with it
   * over the length of its exit.
   *
   * Forty-five minutes was the first attempt at the approach and it was visibly wrong on the
   * real band — half an hour before sunset the card was still drawing a flat noon sun on a
   * blue sky, which is not what was outside the window at the time.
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

  /** Smoothstep: 0 to 1 with both ends flat, so a move begins and ends without a jerk. */
  const smooth = (t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

  /*
    The arc, in fractions of the cell.

    x stays right of centre because the readings are left-aligned over this scene: a sun
    that crossed them would make the temperature unreadable for a few hours every afternoon.
    That costs nothing, because the height is what carries the time of day — the horizontal
    sweep is only there so that two moments at the same altitude, one in the morning and one
    in the afternoon, are not the same picture.

    The sun runs x0 to x1 across the day and the moon runs x1 back to x0 across the night,
    which is what makes the changeover one gesture rather than two: the sun goes down at x1
    and the moon comes up at x1, the moon goes down at x0 and the sun comes up at x0. It is
    also the direction the horizon glow has always run at night (see `glow` below), and what
    a body does — under the tile and round.
  */
  const ARC = { x0: 0.50, x1: 0.86, horizon: 0.76, apex: 0.22 };

  /**
   * The changeover's three durations for one particular night.
   *
   * Scaled, because the constants are wall clock and a night is not. At sixty degrees north
   * in June the sun is down for well under an hour, and a fixed three-minute exit, dark and
   * entry taken off both ends of that would leave the moon a negative amount of night to
   * cross — which reads as no moon at all on the one night of the year someone might look
   * for it. Held to a third of the night, so the moon always gets the middle two thirds and
   * the shape of the thing survives all the way to the pole.
   */
  function beats(night) {
    const k = Math.max(0, Math.min(1, night / (3 * EVENT_MS)));
    return { entry: ENTRY_MS * k, dark: DARK_MS * k, exit: EXIT_MS * k, span: EVENT_MS * k };
  }

  /**
   * One body riding one arc: where it is, and how much of it is showing.
   *
   * `from` and `to` are the instants it sits *on* the horizon at either end, and it is
   * `entry` early and `exit` late either side of them, out of sight below the arc's own
   * ends. Position and presence are separate on purpose. Inside the span the body is fully
   * present and its height is sin(pi u), the arc as it always was; outside it the arc is
   * clamped at its end — so the sun that has just set stays at x1 rather than sliding on —
   * and a smoothstep drives it down past DIP while a square law takes the opacity out.
   *
   * The square law is what makes the exit read as sinking rather than dissolving: it holds
   * most of the brightness for the first half of the move, when the body is still visibly
   * above where it was, and takes the rest quickly once it is going under.
   */
  function ride(now, from, to, xFrom, xTo, beat) {
    const length = to - from;
    if (!(length > 0)) return { visible: 0, x: xFrom, alt: -DIP };

    const u = Math.max(0, Math.min(1, (now - from) / length));

    // How far outside the span we are, as a fraction of the move that takes us out of it.
    const early = now < from ? (beat.entry > 0 ? (from - now) / beat.entry : 1) : 0;
    const late  = now > to   ? (beat.exit  > 0 ? (now - to)   / beat.exit  : 1) : 0;
    const off = Math.min(1, Math.max(early, late));

    return {
      x: xFrom + (xTo - xFrom) * u,
      alt: Math.sin(Math.PI * u) - DIP * smooth(off),
      visible: Math.max(0, 1 - off * off)
    };
  }

  /**
   * How warm the light is about one crossing.
   *
   * Asymmetric, because the choreography is. On the daylight side of the crossing the
   * warmth builds over an hour, eased rather than linear — linear spent most of the golden
   * hour looking like nothing at all and then arrived in a rush over the last few minutes,
   * where a quarter sine is more than half warm by halfway through, which is much closer to
   * what the light does. On the night side it is gone in the length of the sun's own move,
   * so that the dark beat starts with no warmth left in the sky at all.
   *
   * Both reach exactly 1 at the crossing, from either side.
   */
  function warmth(now, crossing, sunrise, beat) {
    // Positive while the sun is on the daylight side of this particular crossing.
    const day = sunrise ? now - crossing : crossing - now;

    if (day >= 0)
      return day >= WARM_MS ? 0 : Math.sin((Math.PI / 2) * (1 - day / WARM_MS));

    const move = sunrise ? beat.entry : beat.exit;
    return move > 0 ? 1 - smooth(-day / move) : 0;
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
        sun: { visible: 0, x: ARC.x1, alt: -DIP },
        moon: { visible: 1, x: ARC.x1 + (ARC.x0 - ARC.x1) * t, alt: Math.sin(Math.PI * t) },
        warm: 0,
        glow: 0.5,
        deep: 0,
        nearest: Infinity,
        event: EVENT_MS
      };
    }

    // The response begins with today, so yesterday is today minus a day — wrong by the
    // minute or two the day has lengthened since, which is a pixel at this size.
    const prevRise = rise - DAY_MS;
    const prevSet = set - DAY_MS;
    const nextR = (nextRise != null && nextRise > set) ? nextRise : rise + DAY_MS;

    // Scaled off the shorter of the two nights this day sits between. They differ by a
    // minute or two anywhere anyone lives, and by everything near the pole; taking the
    // shorter means the durations never outgrow the night they have to happen inside,
    // whichever of the two the clock is currently in.
    const beat = beats(Math.min(rise - prevSet, nextR - set));

    /*
      The sun owns the daylight span, and steps out of it at both ends: up out of the
      horizon over the entry before sunrise, down under it over the exit after sunset.

      Three spans, not two, and the third one is the whole of tomorrow's sunrise. The sun
      that climbs out of the horizon before dawn belongs to tomorrow's day, and the response
      carries tomorrow's sunrise but not tomorrow's sunset — so the day after this one is
      taken to be as long as this one, which is out by the minute or two the day has changed
      by and is never seen, because the only part of that span used is the instant at its
      start. Without it the sun was still on *today's* span at dawn, which had ended at
      sunset, so it stayed out of sight until the block rolled forward at the moment of
      sunrise and then appeared, whole, in a single tick. The dark beat before dawn was two
      minutes long instead of forty seconds and ended with the sun switching on.

      The handovers are put inside the dark beat rather than at the edge of the entry. The
      sun is at the far end of its arc when a span ends and the near end when the next one
      begins, which is a jump — invisible, since it is invisible at both, but the card
      transitions the position it is given, and starting that transition at the same instant
      the sun starts fading up would drag a faint sun across the whole cell as it arrived.
      Moved back by the length of the beat it happens with nothing on screen, and has long
      finished by the time there is.
    */
    const nextSet = nextR + dayLength;
    const handover = beat.entry + beat.dark;

    const sun = now < rise - handover
      ? ride(now, prevRise, prevSet, ARC.x0, ARC.x1, beat)
      : now < nextR - handover
        ? ride(now, rise, set, ARC.x0, ARC.x1, beat)
        : ride(now, nextR, nextSet, ARC.x0, ARC.x1, beat);

    /*
      The moon owns what is left of the night once the sun's exit, the dark beat and the
      moon's own rise have been taken off the front — and the same three off the back, in
      the other order. That inset is the whole of the choreography: it is what puts an empty
      sky between the two bodies instead of overlapping them, and it needs no clock of its
      own, because both events are defined off the sunset and sunrise that bracket the
      night.

      Right to left, against the sun. It rises at x1, where the sun set, and sets at x0,
      where the sun will rise.
    */
    const inset = beat.exit + beat.dark + beat.entry;
    const moon = now < set
      ? ride(now, prevSet + inset, rise - inset, ARC.x1, ARC.x0, beat)
      : ride(now, set + inset, nextR - inset, ARC.x1, ARC.x0, beat);

    // The warmth belongs to whichever crossing is nearest, not to the span we are in: the
    // last of the light after sunset and the first of it before sunrise are the same
    // colour, because they are the same event seen from either side of it.
    let warm = 0;
    let nearest = Infinity;
    for (const [crossing, sunrise] of [[prevSet, false], [rise, true], [set, false], [nextR, true]]) {
      warm = Math.max(warm, warmth(now, crossing, sunrise, beat));
      nearest = Math.min(nearest, Math.abs(now - crossing));
    }

    /*
      How deep the card is, which is the dark beat itself.

      Not a fourth interval to keep in step with the other three — it is derived from them.
      Exactly one body is up at any ordinary moment of any ordinary day, so one minus the
      two of them is zero all day and all night, rises as the sun goes out, sits at one
      through the beat with nothing in the sky, and falls again as the moon comes up. The
      envelope cannot drift out of time with the movements because it *is* the movements.
    */
    const deep = Math.max(0, Math.min(1, 1 - sun.visible - moon.visible));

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

    // `nearest` and `event` are not drawn. They are how the caller knows whether anything
    // is happening, and therefore how often it has to ask again — see the note on the tick.
    return { daylight, sun, moon, warm, glow, deep, nearest, event: beat.span };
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
      default: {
        // "Feels like" is only worth the space when it disagrees with the reading — but
        // "disagrees" has to be judged at the precision the reading is actually shown to,
        // and it was not. The temperature renders through CutoutKit.format, which gives one
        // decimal below 100; the comparison rounded both numbers to whole degrees. So 38.3
        // against an apparent 37.8 was declared identical and the line vanished, while the
        // cell displayed 38.3 next to nothing at all. Half a degree suppressed for looking
        // the same as a number the user was never shown.
        //
        // In a dry, windy summer the two agree to the degree most of the time, which is why
        // this read as a missing reading rather than a rounding quirk: the slot was simply
        // always empty. Comparing the rendered strings means the line is hidden only when it
        // would genuinely repeat what is already on screen, character for character.
        if (state.feels == null || state.value == null) return '';

        const feels = CutoutKit.format(state.feels);
        return feels === CutoutKit.format(state.value) ? '' : `feels ${feels}°`;
      }
    }
  }

  /** Puts one body on its track. `x` and `alt` are already in the arc's own terms. */
  function place(track, at) {
    const x = Math.max(0, Math.min(1, at.x));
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
    const shift = offsetMs();
    const now = sky(
      Date.now() + shift,
      instant(state.sunrise, shift),
      instant(state.sunset, shift),
      instant(state.sunriseNext, shift));

    if (!now) return false;

    card.dataset.track = '1';
    card.dataset.day = now.daylight ? '1' : '0';

    /*
      How often to look again, and how long the card has to get there.

      Away from a crossing the sky is a still picture: over a fourteen-hour day the sun
      crosses a third of the cell, which on a 260px tile is a tenth of a pixel a minute. A
      minute between samples is far below anything anyone could see, and a twenty-second
      glide inside it lets the card settle and then sit still, which is what a card that is
      on screen permanently should mostly be doing.

      Through the changeover it is not a still picture — the sun covers a third of the cell
      in seventy seconds — and sampling that once a minute would land each movement up to a
      minute late and draw it in two steps. So the tick tightens to a few seconds while a
      crossing is within reach, and the glide comes down to match it: a transition longer
      than the interval that feeds it is permanent lag, which is the mush this was supposed
      to remove.

      Both switch over six or seven minutes out from the crossing, where the sun is still
      moving at its daytime tenth of a pixel and there is nothing to see change.
    */
    const busy = now.nearest <= now.event + 2 * 60000;
    tempo = busy ? FAST_MS : SLOW_MS;
    card.style.setProperty('--glide', (busy ? FAST_MS : GLIDE_MS) / 1000 + 's');

    place(sunTrack, now.sun);
    place(moonTrack, now.moon);

    const glowX = ARC.x0 + (ARC.x1 - ARC.x0) * now.glow;
    card.style.setProperty('--sun-x', (glowX * 100).toFixed(2) + '%');
    card.style.setProperty('--warm', now.warm.toFixed(3));
    card.style.setProperty('--deep', now.deep.toFixed(3));
    return true;
  }

  /**
   * The location's offset from UTC in milliseconds, or the viewer's own where the source
   * cannot say.
   *
   * The fallback is right whenever the machine and the weather are in the same zone, which
   * is the common case and the only one a config too old to carry an offset can have been
   * written for.
   */
  function offsetMs() {
    return 1000 * (state.utcOffset != null && isFinite(Number(state.utcOffset))
      ? Number(state.utcOffset)
      : -new Date().getTimezoneOffset() * 60);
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

    place(sunTrack, { x: 0.68, alt: 0.85, visible: day ? 1 : 0 });
    place(moonTrack, { x: 0.68, alt: 0.85, visible: day ? 0 : 1 });
    card.style.setProperty('--warm', '0');
    card.style.setProperty('--deep', '0');

    // Nothing here moves, so nothing here needs asking about often.
    tempo = SLOW_MS;
    card.style.setProperty('--glide', GLIDE_MS / 1000 + 's');
  }

  /**
   * The time, where the weather is.
   *
   * The location's clock rather than the machine's, because it is the clock the rest of the
   * card is already keeping: the sun on this cell is at the height it is at *there*, and a
   * number beside it reading half past four while the sky behind it is plainly at sunset
   * would make the two halves of one cell disagree. Where the machine and the weather are
   * in the same zone — which is nearly always — the two are the same reading anyway.
   *
   * Built by shifting `now` by the location's offset and then reading the UTC fields, which
   * is the same trick `instant` uses on the sunrise strings and for the same reason: the
   * viewer's own zone must not get a vote.
   *
   * Twenty-four hour unless the setting says otherwise, so an absent setting, an unknown
   * value and a config that predates the clock entirely all land on the default.
   */
  function drawClock() {
    const local = new Date(Date.now() + offsetMs());
    const h = local.getUTCHours();
    const m = local.getUTCMinutes();
    const half = String(s.clock ?? '24') === '12';

    const shown = half ? (h % 12 === 0 ? 12 : h % 12) : h;
    const pad = (n) => (n < 10 ? '0' : '') + n;

    elTime.textContent = (half ? String(shown) : pad(shown)) + ':' + pad(m);
    elMer.textContent = half ? (h < 12 ? 'AM' : 'PM') : '';
  }

  function render() {
    const { cond, text } = scene(state.code);
    card.dataset.cond = cond;

    drawMoon(Date.now());
    if (!trackSky()) untrackedSky();

    drawClock();
    elCond.textContent = text;
    elTemp.textContent = state.value == null ? '—' : CutoutKit.format(state.value);
    elDet.textContent = detailText();
  }

  /*
    The tick.

    Two rates, chosen by `trackSky` from how near the sky is to a crossing, and a third
    constraint on top of both: the clock. A minute that changed up to fifty-nine seconds
    late would be the most obviously wrong thing on the band, so every wait is cut short at
    the next minute boundary of the clock actually being displayed — which is why the offset
    is applied before the remainder is taken, for the handful of zones that are not a whole
    number of hours from UTC.

    A chain of timeouts rather than an interval, because the rate changes; and the delay is
    recomputed from the clock each time rather than accumulated, so it cannot drift.
  */
  const FAST_MS = 3200;
  const SLOW_MS = 60000;
  const GLIDE_MS = 20000;

  let tempo = SLOW_MS;
  let timer = null;

  function schedule() {
    clearTimeout(timer);

    const local = Date.now() + offsetMs();
    const toMinute = 60000 - (((local % 60000) + 60000) % 60000);

    timer = setTimeout(() => { render(); schedule(); },
      Math.max(250, Math.min(tempo, toMinute)));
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

    // Renders rather than rescheduling: changing the clock between 24 and 12 hour has to
    // show on the card at once, and the tick it is already waiting on is at most a minute
    // away and is measured from the clock, not from this.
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

  /*
    Deliberately not interactive.

    This cell is a display. There is nothing on it to press, nothing it does on a click,
    and nothing it reveals on hover — so it must not light up, must not take the cursor,
    and must not swallow a click aimed at the desktop behind the band.

    That is one call, not a set of suppressions. `CutoutKit.interactive` is what adds the
    hover and press classes the shared stylesheet draws, and it is also what calls
    `cutout.reportLayout` — and a reported rect is the only thing that makes the overlay
    hit-testable over this cell at all. Without it the host never captures the pointer
    here, so there is no hover state to suppress and no press state to override. The
    manifest asks for no `interactive` capability either, so the widget could not report a
    rect even if some future edit tried to.

    Changing where the weather is lives in the settings window, on the cell's own row,
    which is where every other property of every other cell is changed.
  */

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

    // Started only once the card is settled, so the first thing the loop ever does is
    // measure a real interval from a correct picture.
    schedule();
  }, 250);
})();
