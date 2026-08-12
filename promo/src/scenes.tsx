import React from 'react';
import { Img, interpolate, staticFile, useCurrentFrame } from 'remotion';
import { C, F } from './theme';
import { Bg, Callout, Caption, Gadget, Monitor, Win, ease, useIn, usePop } from './parts';

/**
 * One desk, drawn the same way every time it appears.
 *
 * The geometry is shared rather than per-scene so the monitors do not shift between cuts —
 * the whole argument is that one strip of one screen stays exactly where it is, and a desk
 * that jumps a few pixels every scene undermines it before the narration gets going.
 */
const MAIN = { x: 205, y: 205, w: 880, h: 548 };
const SIDE = { x: 1160, y: 250, w: 545, h: 470 };

/** Height of the band inside the side monitor, at the screenshot's own aspect ratio. */
const BAND_H = Math.round((SIDE.w * 160) / 1080);

/**
 * The real band, drawn at the top of whichever monitor it is placed in.
 *
 * The height is passed in rather than fixed, because the monitor is not the same size in
 * every scene — and a band drawn at one height while the desktop below it starts at another
 * leaves a strip of nothing between them, which is precisely the seam the app does not have.
 */
const Band: React.FC<{ height: number; opacity?: number }> = ({ height, opacity = 1 }) => (
  <Img
    src={staticFile('shots/band.png')}
    style={{ width: '100%', height, objectFit: 'cover', display: 'block', opacity }}
  />
);

/** The band's height for a monitor of this width, at the screenshot's own aspect ratio. */
const bandFor = (width: number) => Math.round((width * 160) / 1080);

// ───────────────────────────────────────────────────────────────────── 1. the setup

export const SceneDesks: React.FC<{ caption: string }> = ({ caption }) => {
  const desk = useIn(0, 26);
  const gadget = usePop(30);

  return (
    <Bg>
      <div style={{ opacity: desk, transform: `translateY(${(1 - desk) * 18}px)` }}>
        <Monitor {...MAIN}>
          <Win x={34} y={34} w={MAIN.w - 68} h={MAIN.h - 68} title="whatever you were doing" lines={9} />
        </Monitor>

        <Monitor {...SIDE}>
          <Gadget x={SIDE.w - 206} y={26} opacity={gadget} scale={0.86 + gadget * 0.14} />
        </Monitor>
      </div>
      <Caption text={caption} />
    </Bg>
  );
};

// ───────────────────────────────────────────────────────────────── 2. and it is gone

export const SceneBuried: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();
  // Late, and deliberately. The gadget has to be seen before it is buried, or the shot is
  // just a window arriving — and this is the only beat in a fifteen-second cut that gets to
  // state the problem at all.
  const slide = interpolate(frame, [46, 72], [SIDE.w, 0], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 4),
  });

  return (
    <Bg>
      <Monitor {...MAIN}>
        <Win x={34} y={34} w={MAIN.w - 68} h={MAIN.h - 68} title="whatever you were doing" lines={9} />
      </Monitor>

      <Monitor {...SIDE}>
        <Gadget x={SIDE.w - 206} y={26} z={1} />
        {/* The window that covers it. Full-bleed, because this is what actually happens:
            nobody opens a small window on the monitor they were using to watch something. */}
        <div style={{ position: 'absolute', inset: 0, transform: `translateX(${slide}px)`, zIndex: 4 }}>
          <Win x={0} y={0} w={SIDE.w} h={SIDE.h} title="anything else" lines={9} shadow />
        </div>
      </Monitor>

      <Caption text={caption} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────── 3. now it is in the way

export const SceneOnTop: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();
  const pop = usePop(4, 140);

  // A small unsettled drift. It is on top of everything and it never quite belongs.
  const drift = Math.sin(frame / 9) * 2.5;

  return (
    <Bg>
      <Monitor {...MAIN}>
        <Win x={34} y={34} w={MAIN.w - 68} h={MAIN.h - 68} title="whatever you were doing" lines={9} />
      </Monitor>

      <Monitor {...SIDE} glow={C.warmGlow}>
        <Win x={0} y={0} w={SIDE.w} h={SIDE.h} title="anything else" lines={9} />
        <div style={{ position: 'absolute', inset: 0, zIndex: 9, transform: `translateY(${drift}px) scale(${0.9 + pop * 0.1})` }}>
          <Gadget x={SIDE.w - 210} y={116} z={9} lit opacity={pop} />
        </div>
      </Monitor>

      <Caption text={caption} />
    </Bg>
  );
};

// ─────────────────────────────────────────────────────────────────── 4. the diagnosis

export const SceneInsight: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();

  return (
    <Bg>
      {[0, 1, 2, 3].map((i) => {
        const t = interpolate(frame - i * 6, [0, 20], [0, 1], {
          extrapolateLeft: 'clamp',
          extrapolateRight: 'clamp',
          easing: (x) => 1 - Math.pow(1 - x, 3),
        });
        return (
          <div key={i} style={{ opacity: t * 0.92, transform: `translate(${(1 - t) * 40}px, 0)` }}>
            <Win
              x={560 + i * 78}
              y={210 + i * 62}
              w={640}
              h={340}
              tint={i === 3 ? '#1D2230' : C.surface}
              title={['inbox', 'browser', 'editor', 'the monitor you wanted'][i]}
              lines={6}
              z={i}
            />
          </div>
        );
      })}

      <div style={{ position: 'absolute', left: 0, right: 0, top: 96, textAlign: 'center' }}>
        <span
          style={{
            fontFamily: F.display,
            fontSize: 84,
            fontWeight: 700,
            letterSpacing: -3,
            color: C.warm,
            opacity: useIn(30, 20),
          }}
        >
          Windows overlap.
        </span>
      </div>

      <Caption text={caption} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────────────────── 5. the turn

export const SceneTurn: React.FC<{ caption: string }> = ({ caption }) => {
  const logo = usePop(0, 160);

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          inset: 0,
          display: 'flex',
          flexDirection: 'column',
          alignItems: 'center',
          justifyContent: 'center',
          gap: 34,
          paddingBottom: 110,
        }}
      >
        <Img
          src={staticFile('shots/icon.png')}
          style={{
            width: 132,
            height: 132,
            opacity: logo,
            transform: `scale(${0.7 + logo * 0.3})`,
            filter: `drop-shadow(0 0 46px ${C.accentGlow})`,
          }}
        />
        <div
          style={{
            fontFamily: F.display,
            fontSize: 104,
            fontWeight: 700,
            letterSpacing: -3.4,
            opacity: useIn(12, 22),
          }}
        >
          So Monitorly <span style={{ color: C.accent }}>isn't one.</span>
        </div>
      </div>
      <Caption text={caption} />
    </Bg>
  );
};

// ─────────────────────────────────────────────────────────────────── 6. the mechanism

export const SceneMechanism: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();

  // The strip is carved out: the desktop area shrinks and the band takes what it gave up.
  const carve = interpolate(frame, [10, 42], [0, 1], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 3),
  });

  const big = { x: 620, y: 190, w: 900, h: 620 };
  const bandH = Math.round((big.w * 160) / 1080) * carve;

  return (
    <Bg>
      <Monitor {...big} glow={carve > 0.4 ? C.accentGlow : undefined}>
        <Band height={bandH} opacity={carve} />
        <div style={{ position: 'absolute', top: bandH, left: 0, right: 0, bottom: 0 }}>
          <Win x={26} y={26} w={big.w - 52} h={big.h - bandH - 52} title="desktop" lines={8} />
        </div>

        {/* Where the desktop now ends. */}
        <div
          style={{
            position: 'absolute',
            top: bandH,
            left: 0,
            right: 0,
            height: 2,
            background: `repeating-linear-gradient(90deg, ${C.accent} 0 10px, transparent 10px 20px)`,
            opacity: carve,
          }}
        />
      </Monitor>

      <div style={{ position: 'absolute', left: 150, top: 300, width: 400 }}>
        <div
          style={{
            fontFamily: F.mono,
            fontSize: 22,
            color: C.accent,
            letterSpacing: 1,
            opacity: useIn(24, 16),
          }}
        >
          SHAppBarMessage
        </div>
        <div
          style={{
            fontFamily: F.text,
            fontSize: 26,
            color: C.inkDim,
            marginTop: 12,
            lineHeight: 1.4,
            opacity: useIn(32, 16),
          }}
        >
          The same thing the taskbar registers itself as.
        </div>
      </div>

      <Caption text={caption} />
    </Bg>
  );
};

// ────────────────────────────────────────────────────────────────────── 7. the payoff

export const ScenePayoff: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();
  const big = { x: 620, y: 190, w: 900, h: 620 };
  const bandH = Math.round((big.w * 160) / 1080);

  // A window maximizes -- and stops.
  const grow = interpolate(frame, [8, 34], [0, 1], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 4),
  });

  const wx = interpolate(grow, [0, 1], [180, 0]);
  const wy = interpolate(grow, [0, 1], [300, bandH]);
  const ww = interpolate(grow, [0, 1], [420, big.w]);
  const wh = interpolate(grow, [0, 1], [260, big.h - bandH]);

  // Always evaluated. Gating the hook on `grow` changed the hook count between frames, which
  // is exactly the kind of thing React refuses at render time rather than tolerating.
  const thud = ease(frame, 36, 10) * (grow > 0.98 ? 1 : 0);

  return (
    <Bg>
      <Monitor {...big} glow={C.accentGlow}>
        <Band height={bandH} />
        <Win x={wx} y={wy} w={ww} h={wh} title="maximized" lines={10} z={2} />
        {/* The line it stopped at, flashed once on arrival. */}
        <div
          style={{
            position: 'absolute',
            top: bandH,
            left: 0,
            right: 0,
            height: 3,
            background: C.accent,
            opacity: thud * 0.9,
            zIndex: 3,
          }}
        />
      </Monitor>

      <div style={{ position: 'absolute', left: 150, top: 330, width: 400 }}>
        {['Nothing covers it.', 'Nothing has to move.', 'It never takes focus.'].map((line, i) => (
          <div
            key={line}
            style={{
              fontFamily: F.display,
              fontSize: 34,
              fontWeight: 600,
              letterSpacing: -0.8,
              color: i === 0 ? C.ink : C.inkDim,
              marginBottom: 16,
              opacity: ease(frame, 20 + i * 12, 16),
            }}
          >
            {line}
          </div>
        ))}
      </div>

      <Caption text={caption} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────────────── 8. what is in it

export const SceneContents: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();
  const t = useIn(0, 24);

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          left: 110,
          right: 110,
          top: 250,
          opacity: t,
          transform: `scale(${0.97 + t * 0.03})`,
        }}
      >
        <Img
          src={staticFile('shots/band.png')}
          style={{
            width: '100%',
            display: 'block',
            borderRadius: 10,
            boxShadow: `0 0 90px ${C.accentGlow}, 0 30px 70px rgba(0,0,0,0.6)`,
          }}
        />
      </div>

      {/* Labels over the cells they name, each dropping a tick onto the band.
          Positioned from the cell's own share of the band's width rather than by eye, so a
          label always lands over the thing it is labelling. */}
      {(
        [
          [0.115, 'Live weather', 14],
          [0.33, 'Processor', 22],
          [0.51, 'Graphics', 29],
          [0.69, 'Memory', 36],
          [0.885, 'Ambient', 43],
        ] as const
      ).map(([at, label, delay]) => {
        const t = ease(frame, delay, 16);
        const x = 110 + 1700 * at;

        return (
          <div key={label} style={{ position: 'absolute', left: x, top: 160, opacity: t }}>
            <div
              style={{
                transform: 'translateX(-50%)',
                fontFamily: F.text,
                fontSize: 23,
                color: C.ink,
                whiteSpace: 'nowrap',
                textAlign: 'center',
              }}
            >
              {label}
            </div>
            <div
              style={{
                width: 2,
                height: 62 * t,
                margin: '10px auto 0',
                background: `linear-gradient(${C.accent}, ${C.accentGlow})`,
              }}
            />
          </div>
        );
      })}

      <div
        style={{
          position: 'absolute',
          left: 0,
          right: 0,
          top: 566,
          textAlign: 'center',
          fontFamily: F.text,
          fontSize: 25,
          color: C.inkDim,
          opacity: ease(frame, 48, 18),
        }}
      >
        Temperatures · fan speeds · clock rates · disk · network
      </div>

      <Caption text={caption} />
    </Bg>
  );
};

// ─────────────────────────────────────────────────────────────────── 9. write your own

export const SceneExtend: React.FC<{ caption: string }> = ({ caption }) => {
  const frame = useCurrentFrame();
  const t = useIn(0, 22);
  const code = [
    ['cutout', '.onData', '(d => {'],
    ['  value', '.textContent', ' = d.value;'],
    ['});', '', ''],
  ];

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          left: 300,
          top: 250,
          width: 1320,
          borderRadius: 14,
          background: C.surface,
          border: `1px solid ${C.surfaceEdge}`,
          boxShadow: '0 30px 80px rgba(0,0,0,0.6)',
          overflow: 'hidden',
          opacity: t,
          transform: `translateY(${(1 - t) * 20}px)`,
        }}
      >
        <div
          style={{
            padding: '14px 22px',
            borderBottom: `1px solid ${C.surfaceEdge}`,
            fontFamily: F.mono,
            fontSize: 19,
            color: C.inkDim,
          }}
        >
          widgets/my-widget/widget.js
        </div>
        <div style={{ padding: '34px 40px', fontFamily: F.mono, fontSize: 32, lineHeight: 1.75 }}>
          {code.map((line, i) => (
            <div key={i} style={{ opacity: ease(frame, 14 + i * 8, 14) }}>
              <span style={{ color: C.accent }}>{line[0]}</span>
              <span style={{ color: C.ink }}>{line[1]}</span>
              <span style={{ color: C.inkDim }}>{line[2]}</span>
            </div>
          ))}
        </div>
      </div>

      <div
        style={{
          position: 'absolute',
          left: 0,
          right: 0,
          top: 560,
          textAlign: 'center',
          fontFamily: F.text,
          fontSize: 27,
          color: C.inkDim,
          opacity: useIn(40, 18),
        }}
      >
        Ten of them ship with it. Copy the closest one.
      </div>

      <Caption text={caption} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────────────────── 10. the close

export const SceneClose: React.FC<{ caption: string }> = ({ caption }) => {
  const t = useIn(0, 26);

  return (
    <Bg>
      <div style={{ opacity: t }}>
        <Monitor {...MAIN}>
          <Win x={30} y={30} w={MAIN.w - 60} h={MAIN.h - 60} title="whatever you were doing" lines={9} />
        </Monitor>

        <Monitor {...SIDE} glow={C.accentGlow}>
          <Band height={BAND_H} />
          <div style={{ position: 'absolute', top: BAND_H, left: 0, right: 0, bottom: 0 }}>
            <Win x={18} y={18} w={SIDE.w - 36} h={SIDE.h - BAND_H - 36} title="and this" lines={7} />
          </div>
        </Monitor>
      </div>

      <Caption text={caption} />
    </Bg>
  );
};

// ────────────────────────────────────────────────────────────────────────── 11. the ask

export const SceneCta: React.FC<{ caption: string }> = ({ caption }) => {
  const logo = usePop(0, 170);
  const name = useIn(10, 20);
  const url = useIn(24, 20);

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          inset: 0,
          display: 'flex',
          flexDirection: 'column',
          alignItems: 'center',
          justifyContent: 'center',
          gap: 26,
          paddingBottom: 130,
        }}
      >
        <Img
          src={staticFile('shots/icon.png')}
          style={{
            width: 150,
            height: 150,
            opacity: logo,
            transform: `scale(${0.72 + logo * 0.28})`,
            filter: `drop-shadow(0 0 54px ${C.accentGlow})`,
          }}
        />
        <div
          style={{
            fontFamily: F.display,
            fontSize: 118,
            fontWeight: 700,
            letterSpacing: -4,
            opacity: name,
            transform: `translateY(${(1 - name) * 16}px)`,
          }}
        >
          Monitorly
        </div>
        <div
          style={{
            fontFamily: F.text,
            fontSize: 30,
            color: C.inkDim,
            opacity: url,
            letterSpacing: 0.4,
          }}
        >
          Free · open source · never asks for administrator
        </div>
        <div
          style={{
            marginTop: 10,
            fontFamily: F.mono,
            fontSize: 30,
            color: C.accent,
            opacity: url,
          }}
        >
          github.com/slmnsrf/monitorly
        </div>
      </div>
      <Caption text={caption} />
    </Bg>
  );
};

export const SCENES: Record<string, React.FC<{ caption: string }>> = {
  desks: SceneDesks,
  buried: SceneBuried,
  ontop: SceneOnTop,
  insight: SceneInsight,
  turn: SceneTurn,
  mechanism: SceneMechanism,
  payoff: ScenePayoff,
  contents: SceneContents,
  extend: SceneExtend,
  close: SceneClose,
  cta: SceneCta,
};
