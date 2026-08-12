import { Img, staticFile } from 'remotion';
import { C, MONO, Rect, clamp01, ease, lerp, lerpRect, snapEase, softEase } from './layout';
import { CLAIM, CLAIM_DUR, Pane } from './schedule';

// --- pure motion helpers (never a hook in here) ------------------------------

const inset = (r: Rect, n: number): Rect => ({
  x: r.x + n,
  y: r.y + n,
  w: r.w - n * 2,
  h: r.h - n * 2,
});

export const rectAt = (p: Pane, f: number): Rect => {
  let cur = inset(p.keys[0].r, 20);
  for (let i = 0; i < p.keys.length; i++) {
    const k = p.keys[i];
    if (f < k.at) break;
    if (f < k.at + k.dur) return lerpRect(cur, k.r, snapEase((f - k.at) / k.dur));
    cur = k.r;
  }
  return cur;
};

export const zAt = (p: Pane, f: number): number => {
  let z = p.z;
  if (p.zKeys) for (const k of p.zKeys) if (f >= k.at) z = k.z;
  return z;
};

/** How long ago this pane last came to a dead stop, for the edge flash. */
const sinceLanding = (p: Pane, f: number): number => {
  let last = -999;
  for (const k of p.keys) if (f >= k.at + k.dur) last = k.at + k.dur;
  return f - last;
};

const rnd = (n: number) => {
  const x = Math.sin(n * 127.1 + 311.7) * 43758.5453;
  return x - Math.floor(x);
};

// --- pane interiors. Abstract on purpose: no word of the film's gets in here. -

const DocBody: React.FC<{ seed: number; w: number; h: number; dy: number }> = ({ seed, w, h, dy }) => {
  const pad = Math.min(34, w * 0.06);
  const rows: React.ReactNode[] = [];
  const n = Math.max(0, Math.floor((h + 400) / 26));
  for (let i = 0; i < n; i++) {
    const r = rnd(seed * 13 + i);
    const isHead = i % 9 === 0;
    const wpc = isHead ? 34 + r * 16 : 22 + r * 68;
    rows.push(
      <div
        key={i}
        style={{
          height: isHead ? 11 : 7,
          width: `${wpc}%`,
          marginTop: isHead ? 22 : 0,
          marginBottom: isHead ? 12 : 12,
          borderRadius: 2,
          background: isHead ? C.paneLine : i % 3 === 2 ? '#2A313C' : '#333B48',
        }}
      />,
    );
  }
  return (
    <div style={{ position: 'absolute', inset: 0, overflow: 'hidden' }}>
      <div style={{ position: 'absolute', left: pad, right: pad, top: pad + dy }}>{rows}</div>
    </div>
  );
};

const GridBody: React.FC<{ seed: number; w: number; h: number }> = ({ seed, w, h }) => {
  const pad = 26;
  const cols = w > 900 ? 5 : 3;
  const gap = 14;
  const cw = (w - pad * 2 - gap * (cols - 1)) / cols;
  const ch = Math.min(120, cw * 0.62);
  const rowsN = Math.max(1, Math.floor((h - pad * 2 + gap) / (ch + gap)));
  const cells: React.ReactNode[] = [];
  for (let i = 0; i < cols * rowsN; i++) {
    const r = rnd(seed * 7 + i * 3);
    cells.push(
      <div
        key={i}
        style={{
          width: cw,
          height: ch,
          borderRadius: 3,
          background: C.paneBg3,
          border: `1px solid ${C.paneEdge}`,
          position: 'relative',
        }}
      >
        <div
          style={{
            position: 'absolute',
            left: 12,
            bottom: 12,
            height: 6,
            width: `${30 + r * 45}%`,
            borderRadius: 2,
            background: '#39414F',
          }}
        />
      </div>,
    );
  }
  return (
    <div
      style={{
        position: 'absolute',
        inset: 0,
        padding: pad,
        display: 'flex',
        flexWrap: 'wrap',
        gap,
        alignContent: 'flex-start',
        overflow: 'hidden',
      }}
    >
      {cells}
    </div>
  );
};

const SolidBody: React.FC<{ seed: number }> = ({ seed }) => (
  <div style={{ position: 'absolute', inset: 0, overflow: 'hidden', padding: 22 }}>
    <div
      style={{
        position: 'absolute',
        inset: 22,
        borderRadius: 3,
        background:
          rnd(seed) > 0.5
            ? 'linear-gradient(160deg, #2B3341 0%, #1B212B 60%, #141922 100%)'
            : 'linear-gradient(200deg, #2E3644 0%, #1E2530 55%, #161B24 100%)',
      }}
    />
  </div>
);

const CardBody: React.FC<{ f: number }> = ({ f }) => {
  const a = ease(f, 812, 16, softEase);
  const b = ease(f, 826, 16, softEase);
  const c = ease(f, 842, 16, softEase);
  return (
    <div
      style={{
        position: 'absolute',
        inset: 0,
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        fontFamily: MONO,
      }}
    >
      <Img
        src={staticFile('shots/icon.png')}
        style={{ width: 116, height: 116, opacity: a, marginBottom: 34 }}
      />
      <div
        style={{
          fontSize: 78,
          fontWeight: 600,
          letterSpacing: -3,
          color: C.text,
          opacity: a,
          lineHeight: 1,
        }}
      >
        Monitorly
      </div>
      <div style={{ width: 300, height: 1, background: C.paneEdge, margin: '30px 0 26px', opacity: b }} />
      <div style={{ fontSize: 29, color: C.dim, opacity: b, letterSpacing: 0.5 }}>Not a window.</div>
      <div style={{ fontSize: 25, color: C.blue, opacity: c, marginTop: 40, letterSpacing: 0.2 }}>
        github.com/slmnsrf/monitorly
      </div>
    </div>
  );
};

// --- the pane itself ---------------------------------------------------------

export const PaneView: React.FC<{ p: Pane; f: number }> = ({ p, f }) => {
  if (f < p.from - 8 || f >= p.to) return null;

  const target = p.keys[0].r;

  // the snap preview: where it is about to land, before it lands
  if (f < p.from) {
    if (!p.ghost) return null;
    const g = clamp01((f - (p.from - 8)) / 5);
    return (
      <div
        style={{
          position: 'absolute',
          left: target.x,
          top: target.y,
          width: target.w,
          height: target.h,
          border: `2px dashed ${p.kind === 'card' || f > CLAIM ? C.blueDim : C.ghost}`,
          opacity: 0.28 + g * 0.5,
          zIndex: zAt(p, f),
          boxSizing: 'border-box',
        }}
      />
    );
  }

  const r = rectAt(p, f);
  const fadeIn = ease(f, p.from, 5, softEase);
  const fadeOut = 1 - ease(f, p.to - 7, 7, softEase);
  const opacity = Math.min(fadeIn, fadeOut);

  const isBand = p.kind === 'band';
  const isCard = p.kind === 'card';
  // the band sheds its window chrome at the moment it stops being a window
  const shed = isBand ? ease(f, CLAIM, CLAIM_DUR, softEase) : 0;
  const chromeH = isCard ? 0 : isBand ? lerp(26, 0, shed) : 26;
  const radius = isCard ? 0 : isBand ? lerp(9, 0, shed) : 5;
  const shadow = isBand ? 1 - shed : isCard ? 0 : 1;

  const flashT = sinceLanding(p, f);
  const flash = flashT >= 0 && flashT < 9 ? (1 - flashT / 9) * 0.55 : 0;

  const dy = p.scroll
    ? lerp(p.scroll.from, p.scroll.to, ease(f, p.scroll.a, p.scroll.b - p.scroll.a, softEase))
    : 0;

  const bodyH = r.h - chromeH;

  return (
    <div
      style={{
        position: 'absolute',
        left: r.x,
        top: r.y,
        width: r.w,
        height: r.h,
        zIndex: zAt(p, f),
        opacity,
        borderRadius: radius,
        overflow: 'hidden',
        background: isCard ? '#0A0C10' : isBand ? '#0E1016' : C.paneBg,
        border: isBand && shed > 0.7 ? 'none' : `1px solid ${C.paneEdge}`,
        boxSizing: 'border-box',
        boxShadow: shadow > 0.02 ? `0 ${18 * shadow}px ${46 * shadow}px rgba(0,0,0,${0.62 * shadow})` : 'none',
      }}
    >
      {/* window chrome — bars and buttons, never a label */}
      {chromeH > 0.5 ? (
        <div
          style={{
            position: 'absolute',
            left: 0,
            top: 0,
            width: '100%',
            height: chromeH,
            background: C.paneChrome,
            borderBottom: `1px solid ${C.paneEdge}`,
            overflow: 'hidden',
          }}
        >
          <div style={{ position: 'absolute', right: 14, top: chromeH / 2 - 1, display: 'flex', gap: 9 }}>
            <div style={{ width: 11, height: 2, background: C.faint }} />
            <div style={{ width: 11, height: 2, background: C.faint }} />
            <div style={{ width: 11, height: 2, background: C.faint }} />
          </div>
        </div>
      ) : null}

      <div style={{ position: 'absolute', left: 0, top: chromeH, width: '100%', height: bodyH }}>
        {isBand ? (
          <Img
            src={staticFile('shots/band.png')}
            style={{ width: '100%', height: '100%', display: 'block' }}
          />
        ) : null}
        {p.kind === 'doc' ? <DocBody seed={p.seed} w={r.w} h={bodyH} dy={dy} /> : null}
        {p.kind === 'grid' ? <GridBody seed={p.seed} w={r.w} h={bodyH} /> : null}
        {p.kind === 'solid' ? <SolidBody seed={p.seed} /> : null}
        {isCard ? <CardBody f={f} /> : null}
      </div>

      {/* the edge flash: it just came to a dead stop */}
      {flash > 0.01 ? (
        <div
          style={{
            position: 'absolute',
            inset: 0,
            border: `1px solid ${isBand && f > CLAIM ? C.blue : '#8DA0BC'}`,
            opacity: flash,
            borderRadius: radius,
            boxSizing: 'border-box',
          }}
        />
      ) : null}
    </div>
  );
};
