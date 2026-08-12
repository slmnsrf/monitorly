/*
  Eleven ambient presets on one canvas.

  Canvas rather than CSS keyframes on a pile of divs: a band is always on screen, so the
  cost of an idle animation matters, and one canvas repainting a few hundred primitives is
  far cheaper than the compositor tracking a few hundred animated layers. It also means
  every preset can read the theme's accent at draw time, so switching template recolours
  the animation instead of leaving it the colour it was born with.
*/

const card = document.getElementById('card');
const canvas = document.getElementById('sky');
const ctx = canvas.getContext('2d');

const still = matchMedia('(prefers-reduced-motion: reduce)').matches;

let w = 0, h = 0, dpr = 1;
let preset = 'aurora';
let speed = 1;
let density = 1;
let accent = [76, 154, 255];
let ink = [232, 237, 245];

cutout.onThemeChange(theme => {
  CutoutKit.applyTheme(theme);
  accent = rgb(theme && theme.accent) || accent;
  ink = rgb(theme && theme.ink) || ink;
});

function clamp(n, lo, hi) { return Math.max(lo, Math.min(hi, n)); }

/** '#4C9AFF' or 'rgba(…)' to [r,g,b]. Returns null for anything unparseable. */
function rgb(value) {
  if (!value) return null;

  const hex = /^#([0-9a-f]{6})$/i.exec(value.trim());
  if (hex) {
    const n = parseInt(hex[1], 16);
    return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
  }

  const parts = /rgba?\(([^)]+)\)/i.exec(value);
  if (!parts) return null;

  const nums = parts[1].split(',').map(Number);
  return nums.length >= 3 && nums.every(n => !isNaN(n)) ? nums.slice(0, 3) : null;
}

function paint(colour, alpha) {
  return `rgba(${colour[0]}, ${colour[1]}, ${colour[2]}, ${alpha})`;
}

/* A second colour without a second setting: a preset that needs one bends the accent toward
   the theme's ink, so the pair still moves together when the template changes. */
function mix(a, b, k) {
  return [a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k];
}

function resize() {
  // Backing store in device pixels so the strokes are not soft on a scaled display, with
  // the context scaled so every preset can keep thinking in CSS pixels.
  dpr = Math.min(2, window.devicePixelRatio || 1);
  w = card.clientWidth;
  h = card.clientHeight;
  canvas.width = Math.max(1, Math.round(w * dpr));
  canvas.height = Math.max(1, Math.round(h * dpr));
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  seed();
}

let particles = [];

function seed() {
  // Floored at one. The density floor on a narrow cell rounded the product to zero, and a
  // preset built out of layers then drew nothing at all — an empty rectangle again.
  const base = PRESETS[preset]?.count ?? 0;
  const count = base > 0
    ? Math.max(1, Math.round(base * density * Math.max(0.4, w / 220)))
    : 0;
  particles = [];
  for (let i = 0; i < count; i++) particles.push(PRESETS[preset].spawn(i, count));
}

const PRESETS = {
  /* Slow bands of colour drifting across each other, like a long-exposure sky. */
  aurora: {
    count: 5,
    spawn: (i, n) => ({
      y: (i + 0.5) / n,
      amp: 0.12 + Math.random() * 0.2,
      phase: Math.random() * Math.PI * 2,
      rate: 0.12 + Math.random() * 0.22
    }),
    draw: (t) => {
      ctx.globalCompositeOperation = 'lighter';
      for (const p of particles) {
        const y = h * p.y + Math.sin(t * p.rate + p.phase) * h * p.amp;
        const band = ctx.createLinearGradient(0, y - h * 0.3, 0, y + h * 0.3);
        band.addColorStop(0, paint(accent, 0));
        band.addColorStop(0.5, paint(accent, 0.16));
        band.addColorStop(1, paint(accent, 0));
        ctx.fillStyle = band;
        ctx.fillRect(0, y - h * 0.3, w, h * 0.6);
      }
      ctx.globalCompositeOperation = 'source-over';
    }
  },

  /* Points drifting left, the near ones faster. */
  starfield: {
    count: 46,
    spawn: () => ({
      x: Math.random(),
      y: Math.random(),
      z: 0.25 + Math.random() * 0.75
    }),
    draw: (t, dt) => {
      for (const p of particles) {
        p.x -= dt * 0.06 * p.z;
        if (p.x < -0.02) { p.x = 1.02; p.y = Math.random(); }

        ctx.fillStyle = paint(ink, 0.14 + p.z * 0.5);
        ctx.beginPath();
        ctx.arc(p.x * w, p.y * h, p.z * 1.35, 0, Math.PI * 2);
        ctx.fill();
      }
    }
  },

  /* Stacked sine lines, phase-shifted so the set reads as one moving surface. */
  waves: {
    count: 4,
    spawn: (i, n) => ({ i, n }),
    draw: (t) => {
      ctx.lineWidth = 1.4;
      for (const p of particles) {
        const offset = p.i / p.n;
        ctx.strokeStyle = paint(accent, 0.5 - offset * 0.32);
        ctx.beginPath();
        for (let x = 0; x <= w; x += 4) {
          const k = x / Math.max(1, w);
          const y = h * (0.5 + offset * 0.12)
            + Math.sin(k * 6.5 + t * (0.7 + offset) + offset * 3) * h * (0.16 - offset * 0.02);
          if (x === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        }
        ctx.stroke();
      }
    }
  },

  /* Sparks rising and fading, denser at the base. */
  ember: {
    count: 34,
    spawn: () => ({
      x: Math.random(),
      y: Math.random(),
      rise: 0.05 + Math.random() * 0.12,
      drift: (Math.random() - 0.5) * 0.03,
      r: 0.6 + Math.random() * 1.5
    }),
    draw: (t, dt) => {
      for (const p of particles) {
        p.y -= dt * p.rise;
        p.x += dt * p.drift;
        if (p.y < -0.05) { p.y = 1.05; p.x = Math.random(); }

        // Brightest low down, gone by the top: the fade is what makes them embers
        // rather than dots travelling upwards.
        ctx.fillStyle = paint(accent, Math.max(0, p.y) * 0.75);
        ctx.beginPath();
        ctx.arc(p.x * w, p.y * h, p.r, 0, Math.PI * 2);
        ctx.fill();
      }
    }
  },

  /* A ruled grid with a highlight sweeping across it. */
  grid: {
    count: 0,
    spawn: () => ({}),
    draw: (t) => {
      const pitch = 22;
      ctx.lineWidth = 1;
      ctx.strokeStyle = paint(ink, 0.07);
      ctx.beginPath();
      for (let x = (t * 12) % pitch; x < w; x += pitch) { ctx.moveTo(x, 0); ctx.lineTo(x, h); }
      for (let y = 0; y < h; y += pitch) { ctx.moveTo(0, y); ctx.lineTo(w, y); }
      ctx.stroke();

      const head = ((t * 0.16) % 1.4 - 0.2) * w;
      const sweep = ctx.createLinearGradient(head - w * 0.25, 0, head + w * 0.25, 0);
      sweep.addColorStop(0, paint(accent, 0));
      sweep.addColorStop(0.5, paint(accent, 0.18));
      sweep.addColorStop(1, paint(accent, 0));
      ctx.fillStyle = sweep;
      ctx.fillRect(0, 0, w, h);
    }
  },

  /* Water seen from the side. The level itself rises over about a minute while the surface
     rides two swells whose periods do not divide into each other, so no crest lands in the
     same place twice. Four filled curves, around 160 segments a frame. */
  tide: {
    count: 3,
    spawn: (i, n) => ({
      i, n,
      phase: Math.random() * Math.PI * 2,
      lift: 0.055 + Math.random() * 0.025
    }),
    draw: (t) => {
      // Wavelength held to roughly a constant number of pixels rather than a constant number
      // of cells. Measured in cells, a narrow band got choppy water and a wide one got a
      // single enormous swell, which is one preset reading as two.
      const cycles = clamp(w / 260, 0.55, 2.2);
      const swell = Math.min(h * 0.12, w * 0.1);
      const steps = Math.max(14, Math.ceil(w / 8));

      for (const p of particles) {
        const near = (p.i + 0.5) / p.n;
        const base = h * (0.46 + near * 0.3) + Math.sin(t * p.lift + p.phase) * h * 0.05;
        const amp = swell * (0.5 + near * 0.6);

        // Closed off the edges of the canvas, so the one path can be both filled and stroked
        // and the surface is the only part of the outline that lands anywhere visible.
        ctx.beginPath();
        ctx.moveTo(-4, h + 4);
        for (let s = 0; s <= steps; s++) {
          const u = s / steps;
          ctx.lineTo(-4 + u * (w + 8), base
            + Math.sin(u * cycles * 6.283 + t * 0.11 + p.phase) * amp
            + Math.sin(u * cycles * 10.9 - t * 0.07 + p.phase * 1.7) * amp * 0.4);
        }
        ctx.lineTo(w + 4, h + 4);
        ctx.closePath();

        // The stack's total weight is fixed, so density deepens the water instead of
        // flooding the cell with it.
        const share = 3 / p.n;
        const body = ctx.createLinearGradient(0, base - amp * 1.5, 0, h);
        body.addColorStop(0, paint(accent, Math.min(0.16, 0.15 * share)));
        body.addColorStop(1, paint(mix(accent, ink, 0.3), Math.min(0.05, 0.03 * share)));
        ctx.fillStyle = body;
        ctx.fill();

        ctx.lineWidth = 1;
        ctx.strokeStyle = paint(mix(accent, ink, 0.6), Math.min(0.2, 0.16 * share));
        ctx.stroke();
      }
    }
  },

  /* The whole cell inhaling. The blooms drift on paths of unrelated period, so the field
     never returns to an arrangement it has already held — which is the difference between
     breathing and pulsing. One gradient fill each: the cheapest preset after grid. */
  breathe: {
    count: 3,
    spawn: (i, n) => ({
      i, n,
      cool: i % 2,
      swim: 0.019 + Math.random() * 0.013,
      sway: 0.014 + Math.random() * 0.011,
      pulse: 0.026 + Math.random() * 0.017,
      phase: Math.random() * Math.PI * 2
    }),
    draw: (t) => {
      ctx.globalCompositeOperation = 'lighter';

      // Sized off the short side and spread along the long one, so a bloom is the same object
      // on a wide band as on a tall one rather than a disc on one and a stripe on the other.
      const wide = w >= h;
      const unit = Math.min(w, h);

      // A fixed light budget shared out. Density is the one setting that could otherwise wash
      // the cell white, and this makes it add shapes instead of brightness.
      const glow = Math.min(0.14, 0.44 / particles.length);

      for (const p of particles) {
        const k = (p.i + 0.5) / p.n;
        const along = (wide ? w : h) * (0.14 + k * 0.72)
          + Math.sin(t * p.swim + p.phase) * unit * 0.16;
        const across = (wide ? h : w) * 0.5
          + Math.sin(t * p.sway + p.phase * 1.4) * unit * 0.2;
        const cx = wide ? along : across;
        const cy = wide ? across : along;
        const r = unit * (0.58 + 0.24 * Math.sin(t * p.pulse + p.phase * 0.7));

        const bloom = ctx.createRadialGradient(cx, cy, 0, cx, cy, r);
        bloom.addColorStop(0, paint(p.cool ? mix(accent, ink, 0.45) : accent, glow));
        bloom.addColorStop(0.55, paint(accent, glow * 0.35));
        bloom.addColorStop(1, paint(accent, 0));
        ctx.fillStyle = bloom;
        ctx.fillRect(cx - r, cy - r, r * 2, r * 2);
      }

      ctx.globalCompositeOperation = 'source-over';
    }
  },

  /* Motes settling. A mote's alpha is a half-sine over its own lifetime and no two lifetimes
     are the same length, so each is already invisible by the moment it is put somewhere new
     and the field never turns over all at once. One arc each, forty a frame. */
  dust: {
    count: 30,
    spawn: () => {
      const z = Math.random();
      return {
        x: -0.04 + Math.random() * 1.08,
        y: Math.random(),
        z,
        fall: 0.012 + z * 0.022,
        life: Math.random(),
        span: 17 + Math.random() * 27,
        drift: 0.02 + Math.random() * 0.04,
        rate: 0.08 + Math.random() * 0.12,
        phase: Math.random() * Math.PI * 2
      };
    },
    draw: (t, dt) => {
      for (const p of particles) {
        p.y += dt * p.fall;
        p.life += dt / p.span;

        // Both ways out of the cell reset the lifetime, not only the one that ran out.
        // Recycling on height alone put a mote back at the top mid-life, at full brightness,
        // in plain view.
        if (p.life >= 1 || p.y > 1.06) {
          p.life = 0;
          p.x = -0.04 + Math.random() * 1.08;
          p.y = -0.06 + Math.random() * 0.61;
        }

        // Going out against the floor is what makes this settling rather than falling.
        const a = Math.sin(Math.PI * p.life)
          * (0.1 + p.z * 0.38)
          * clamp((1 - p.y) * 6, 0, 1);

        ctx.fillStyle = paint(mix(ink, accent, p.z * 0.55), a);
        ctx.beginPath();
        ctx.arc((p.x + Math.sin(t * p.rate + p.phase) * p.drift) * w,
          p.y * h, 0.7 + p.z * 1.5, 0, Math.PI * 2);
        ctx.fill();
      }
    }
  },

  /* Ridges receding into haze. Nearer layers slide further in the same time, which is the
     whole of the depth cue, and no layer ever wraps — the phases simply keep growing. One
     filled curve a layer, around 200 segments a frame. */
  dunes: {
    count: 4,
    spawn: (i, n) => ({
      i, n,
      phase: Math.random() * Math.PI * 2,
      wobble: 0.85 + Math.random() * 0.4
    }),
    draw: (t) => {
      // A ridge is held to roughly the same width and the same height in pixels whichever way
      // the cell runs. Keyed to w and h directly it was flat bands on the wide band and
      // spikes on the tall one.
      const cycles = clamp(w / 150, 1.1, 3.2);
      const relief = Math.min(h * 0.5, w * 0.55);
      const steps = Math.max(14, Math.ceil(w / 8));

      for (const p of particles) {
        const near = (p.i + 0.5) / p.n;
        const base = h * (0.5 + near * 0.4);
        const amp = relief * (0.22 + near * 0.3);
        const rate = 0.04 + near * 0.09;
        const f = cycles * p.wobble;

        ctx.beginPath();
        ctx.moveTo(-4, h + 4);
        for (let s = 0; s <= steps; s++) {
          const u = s / steps;
          ctx.lineTo(-4 + u * (w + 8), base - amp * (
            Math.sin(u * f * 6.283 + t * rate + p.phase) * 0.62
            + Math.sin(u * f * 10.7 + t * rate * 1.4 + p.phase * 2.1) * 0.38));
        }
        ctx.lineTo(w + 4, h + 4);
        ctx.closePath();

        // Kept well under the weight the shapes could carry. Ink is nearly white, so a
        // silhouette that read as pleasant fog on its own was the brightest thing on the
        // band once it sat next to a reading.
        const tone = mix(ink, accent, 0.35 + near * 0.4);
        const weight = Math.min(0.15, (0.06 + near * 0.09) * (4 / p.n));
        const slope = ctx.createLinearGradient(0, base - amp, 0, h);
        slope.addColorStop(0, paint(tone, weight));
        slope.addColorStop(1, paint(tone, weight * 0.4));
        ctx.fillStyle = slope;
        ctx.fill();
      }
    }
  },

  /* Rings leaving a source that itself wanders. A ring's alpha is a half-sine over its own
     expansion, so it is at nothing both when it arrives and when it goes and the modulo that
     restarts it can never be caught. Seven arcs and one bloom a frame. */
  ripple: {
    count: 5,
    spawn: () => ({
      off: Math.random(),
      // Unrelated periods, for the same reason waves on a pond do not arrive in step.
      rate: 0.026 + Math.random() * 0.026
    }),
    draw: (t) => {
      const cx = w * (0.5 + 0.12 * Math.sin(t * 0.031));
      const cy = h * (0.5 + 0.12 * Math.sin(t * 0.023 + 1.1));
      const reach = Math.hypot(w, h) * 0.55;

      const source = ctx.createRadialGradient(cx, cy, 0, cx, cy, reach * 0.3);
      source.addColorStop(0, paint(accent, 0.13));
      source.addColorStop(1, paint(accent, 0));
      ctx.fillStyle = source;
      ctx.fillRect(cx - reach * 0.3, cy - reach * 0.3, reach * 0.6, reach * 0.6);

      for (const p of particles) {
        const u = (t * p.rate + p.off) % 1;

        // Eased so a ring leaves the source from a standstill. A radius linear in u carried
        // its whole speed at the instant it appeared, and that read as a pop.
        ctx.lineWidth = 1.5 - u * 0.85;
        ctx.strokeStyle = paint(mix(accent, ink, 0.3), Math.sin(Math.PI * u) * 0.17);
        ctx.beginPath();
        ctx.arc(cx, cy, reach * Math.pow(u, 1.3), 0, Math.PI * 2);
        ctx.stroke();
      }
    }
  },

  /* A drift that turns rather than travels. Angular speed falls off with radius the way it
     does in anything spinning as a fluid instead of as a plate, so the field shears a little
     further apart every minute and never comes round again. Fifty arcs a frame. */
  swirl: {
    count: 40,
    spawn: () => {
      // Square-rooted because a radius drawn flat crowds everything into the middle.
      const r = Math.sqrt(0.05 + Math.random() * 0.95);
      return {
        r,
        angle: Math.random() * Math.PI * 2,
        spin: 0.075 / (0.32 + r),
        breath: 0.028 + Math.random() * 0.03,
        phase: Math.random() * Math.PI * 2,
        size: 0.7 + Math.random() * 1.3
      };
    },
    draw: (t) => {
      for (const p of particles) {
        const a = p.angle + t * p.spin;
        const r = p.r * (1 + 0.07 * Math.sin(t * p.breath + p.phase));

        // The 0.44 keeps the outermost point inside the border at full breath. A dot clipped
        // by the edge is the one hard event in an otherwise soft picture.
        ctx.fillStyle = paint(mix(accent, ink, p.r * 0.5), 0.45 - p.r * 0.25);
        ctx.beginPath();
        ctx.arc(w * (0.5 + Math.cos(a) * r * 0.44),
          h * (0.5 + Math.sin(a) * r * 0.44), p.size, 0, Math.PI * 2);
        ctx.fill();
      }
    }
  }
};

let last = 0;

function frame(now) {
  const seconds = now / 1000;
  const dt = Math.min(0.05, last ? seconds - last : 0);
  last = seconds;

  ctx.clearRect(0, 0, w, h);
  PRESETS[preset].draw(seconds * speed, dt * speed);

  if (!still) requestAnimationFrame(frame);
}

// Settings are bound here, at the foot of the file, rather than beside the other state at
// the top. bindSettings applies immediately, and the callback reads PRESETS — which above
// the table's own declaration is a temporal dead zone, so the first call threw and the
// cell rendered as an empty rectangle with the error swallowed by the frame's handler.
CutoutKit.bindSettings(cfg => {
  preset = PRESETS[cfg.preset] ? cfg.preset : 'aurora';
  speed = clamp(Number(cfg.speed ?? 1) || 1, 0.1, 4);
  density = clamp(Number(cfg.density ?? 1) || 1, 0.2, 3);

  // Whether this cell has a frame decides whether the canvas fades at its edges — see the
  // mask in animation.css. Faded inside a visible border looks like a fault; unfaded with
  // no border leaves a hard rectangle of light in the middle of the band. The host sends
  // `border` with every settings push, so turning the frame off in Settings changes this
  // without the panel being rebuilt.
  card.dataset.bare = cfg.border === false ? '1' : '0';

  seed();
});

new ResizeObserver(resize).observe(card);
resize();

// Reduced motion still gets the picture, just not the movement — a blank cell would be a
// worse answer to "I asked for an animation here" than a still one.
if (still) { PRESETS[preset].draw(0, 0); } else { requestAnimationFrame(frame); }

CutoutKit.interactive(card);
