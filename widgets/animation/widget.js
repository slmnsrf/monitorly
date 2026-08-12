/*
  Six ambient presets on one canvas.

  Canvas rather than CSS keyframes on a pile of divs: a band is always on screen, so the
  cost of an idle animation matters, and one canvas repainting a few hundred primitives is
  far cheaper than the compositor tracking a few hundred animated layers. It also means
  every preset can read the theme's accent at draw time, so switching template recolours
  the animation instead of leaving it the colour it was born with.
*/

const card = document.getElementById('card');
const canvas = document.getElementById('sky');
const ctx = canvas.getContext('2d');
const labelEl = document.getElementById('label');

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
  const count = Math.round((PRESETS[preset]?.count ?? 0) * density * Math.max(0.4, w / 220));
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

  /* Rings expanding from the centre and fading out. */
  pulse: {
    count: 4,
    spawn: (i, n) => ({ offset: i / n }),
    draw: (t) => {
      const max = Math.hypot(w, h) / 2;
      ctx.lineWidth = 1.4;

      for (const p of particles) {
        const phase = (t * 0.22 + p.offset) % 1;
        ctx.strokeStyle = paint(accent, (1 - phase) * 0.45);
        ctx.beginPath();
        ctx.arc(w / 2, h / 2, phase * max, 0, Math.PI * 2);
        ctx.stroke();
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
  labelEl.textContent = (cfg.label || '').toUpperCase();
  seed();
});

new ResizeObserver(resize).observe(card);
resize();

// Reduced motion still gets the picture, just not the movement — a blank cell would be a
// worse answer to "I asked for an animation here" than a still one.
if (still) { PRESETS[preset].draw(0, 0); } else { requestAnimationFrame(frame); }

CutoutKit.interactive(card);
