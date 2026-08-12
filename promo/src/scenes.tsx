import React from 'react';
import { Img, interpolate, staticFile, useCurrentFrame } from 'remotion';
import { C, F } from './theme';
import { Beat, Bg, Gadget, Headline, Monitor, Win, ease, useIn, usePop } from './parts';

/**
 * The desk: two landscape screens and a pivot.
 *
 * Not a generic pair of monitors. The band lives on a portrait screen turned on its side,
 * which is both what the app is for and what makes the argument legible — a strip across the
 * top of a tall screen is obviously a strip, where the same strip on a wide screen looks like
 * a toolbar. The two landscape screens are there to be the work: the thing you are actually
 * doing, that the band is not allowed to interrupt.
 *
 * Screen bottoms share a baseline, because real monitors sit on a real desk. The geometry is
 * defined once and never moves between scenes — the whole claim is that one strip of one
 * screen stays exactly where it is, and a desk that drifts a few pixels per cut argues
 * against it before the narration gets going.
 */
const BASE = 620;

const LEFT = { w: 500, h: 313, x: 162 };
const MAIN = { w: 700, h: 437, x: 710 };
const PIVOT = { w: 300, h: 530, x: 1458 };

const desk = {
  left: { ...LEFT, y: BASE - LEFT.h },
  main: { ...MAIN, y: BASE - MAIN.h },
  pivot: { ...PIVOT, y: BASE - PIVOT.h },
};

/** The pivot screen alone, filling the frame, for the two scenes that are about the band. */
const CLOSE = { x: 1120, y: 90, w: 470, h: 830 };

/** The band's height for a screen of this width, at the screenshot's own aspect ratio. */
const bandFor = (width: number) => Math.round((width * 160) / 1080);

/**
 * The real band, drawn across the top of whichever screen it is placed in.
 *
 * The height is passed in rather than fixed, because the screen is not the same size in every
 * scene — and a band drawn at one height while the desktop below it starts at another leaves a
 * strip of nothing between them, which is precisely the seam the app does not have.
 */
const Band: React.FC<{ height: number; opacity?: number }> = ({ height, opacity = 1 }) => (
  <Img
    src={staticFile('shots/band.png')}
    style={{ width: '100%', height, objectFit: 'cover', display: 'block', opacity }}
  />
);

/** What is on the two landscape screens, and never changes: the work. */
const Work: React.FC = () => (
  <>
    <Monitor {...desk.left}>
      <Win x={22} y={22} w={LEFT.w - 44} h={LEFT.h - 44} title="reference" lines={7} />
    </Monitor>
    <Monitor {...desk.main}>
      <Win x={26} y={26} w={MAIN.w - 52} h={MAIN.h - 52} title="whatever you were doing" lines={9} />
    </Monitor>
  </>
);

/**
 * A slow push toward the pivot screen across a scene.
 *
 * Vox-ish, and it earns its place: the desk has three screens and the video is only about one
 * of them, so the frame closes in on the one that matters instead of leaving the viewer to
 * find it. Scaled about the pivot screen's centre so nothing appears to slide.
 */
const push = (frame: number, from: number, to: number, over = 120) => {
  const k = interpolate(frame, [0, over], [from, to], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 2.6),
  });

  const cx = desk.pivot.x + PIVOT.w / 2;
  const cy = desk.pivot.y + PIVOT.h / 2;
  return { transform: `scale(${k})`, transformOrigin: `${cx}px ${cy}px` };
};

// ───────────────────────────────────────────────────────────────────── 1. the setup

export const SceneDesks: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const arrive = useIn(0, 13);
  const gadget = usePop(10, 150);

  return (
    <Bg>
      <div style={{ opacity: arrive, ...push(frame, 1, 1.035, 84) }}>
        <Work />
        <Monitor {...desk.pivot}>
          <Gadget x={PIVOT.w / 2 - 89} y={40} opacity={gadget} scale={0.86 + gadget * 0.14} />
        </Monitor>
      </div>
      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ───────────────────────────────────────────────────────────────── 2. and it is gone

export const SceneBuried: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();

  // Late, and deliberately. The gadget has to be seen before it is buried, or the shot is
  // just a window arriving.
  const slide = interpolate(frame, [10, 30], [PIVOT.h, 0], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 4),
  });

  return (
    <Bg>
      <div style={push(frame, 1.035, 1.07, 78)}>
        <Work />
        <Monitor {...desk.pivot}>
          <Gadget x={PIVOT.w / 2 - 89} y={40} z={1} />
          {/* Full-bleed, because that is what happens: nobody opens a small window on the
              screen they were using to watch something. */}
          <div style={{ position: 'absolute', inset: 0, transform: `translateY(${slide}px)`, zIndex: 4 }}>
            <Win x={0} y={0} w={PIVOT.w} h={PIVOT.h} title="anything else" lines={12} shadow />
          </div>
        </Monitor>
      </div>
      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────── 3. now it is in the way

export const SceneOnTop: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();

  // Both halves of the line, in order: the window arrives and buries it, then it comes back
  // pinned on top. Narrating "it's gone -- pin it on top" over a shot that only ever shows
  // the second half asks the viewer to take the first half on trust.
  const slide = interpolate(frame, [2, 20], [PIVOT.h, 0], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 4),
  });

  const pop = usePop(32, 150);

  // A small unsettled drift. It is on top of everything and it never quite belongs.
  const drift = Math.sin(frame / 9) * 2.5;

  return (
    <Bg>
      <div style={push(frame, 1.07, 1.105, 84)}>
        <Work />
        <Monitor {...desk.pivot} glow={pop > 0.05 ? C.warmGlow : undefined}>
          <Gadget x={PIVOT.w / 2 - 89} y={40} z={1} opacity={1 - pop} />
          <div style={{ position: 'absolute', inset: 0, transform: `translateY(${slide}px)`, zIndex: 4 }}>
            <Win x={0} y={0} w={PIVOT.w} h={PIVOT.h} title="anything else" lines={12} shadow />
          </div>
          <div
            style={{
              position: 'absolute',
              inset: 0,
              zIndex: 9,
              transform: `translateY(${drift}px) scale(${0.9 + pop * 0.1})`,
            }}
          >
            <Gadget x={PIVOT.w / 2 - 89} y={186} z={9} lit opacity={pop} />
          </div>
        </Monitor>
      </div>
      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ─────────────────────────────────────────────────────────────────── 4. the diagnosis

export const SceneInsight: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();

  return (
    <Bg>
      {[0, 1, 2, 3].map((i) => {
        const t = ease(frame, i * 4, 13);
        return (
          <div key={i} style={{ opacity: t * 0.92, transform: `translate(${(1 - t) * 44}px, 0)` }}>
            <Win
              x={520 + i * 84}
              y={236 + i * 60}
              w={660}
              h={330}
              tint={i === 3 ? '#1D2230' : C.surface}
              title={['inbox', 'browser', 'editor', 'the monitor you wanted'][i]}
              lines={6}
              z={i}
            />
          </div>
        );
      })}

      {/* The line used to be printed twice — once here and once in the caption. With the
          voiceover gone the headline *is* the line, so this scene only draws the picture. */}
      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────────────────── 5. the turn

export const SceneTurn: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const logo = usePop(0, 130);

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
        {/*
          The pivot of the whole film, and it was a small logo on an empty frame. A ring
          leaves the mark and keeps going past it — the one moment the video is allowed to
          be a little theatrical, because it is the sentence everything before it was for.
        */}
        <div style={{ position: 'relative', display: 'grid', placeItems: 'center' }}>
          {[0, 1].map((i) => {
            const r = ease(frame, 4 + i * 9, 46);
            return (
              <div
                key={i}
                style={{
                  position: 'absolute',
                  width: 260,
                  height: 260,
                  borderRadius: '50%',
                  border: `2px solid ${C.accent}`,
                  opacity: (1 - r) * 0.42,
                  transform: `scale(${0.55 + r * 1.5})`,
                }}
              />
            );
          })}

          <Img
            src={staticFile('shots/icon.png')}
            style={{
              width: 232,
              height: 232,
              opacity: logo,
              transform: `scale(${0.66 + logo * 0.34})`,
              filter: `drop-shadow(0 0 70px ${C.accentGlow})`,
            }}
          />
        </div>
      </div>
      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ─────────────────────────────────────────────────────────────────── 6. the mechanism

export const SceneMechanism: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();

  // The strip is carved out: the desktop shrinks and the band takes exactly what it gave up.
  const carve = interpolate(frame, [4, 28], [0, 1], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 3),
  });

  const bandH = bandFor(CLOSE.w) * carve;

  return (
    <Bg>
      <Monitor {...CLOSE} glow={carve > 0.4 ? C.accentGlow : undefined}>
        <Band height={bandH} opacity={carve} />
        <div style={{ position: 'absolute', top: bandH, left: 0, right: 0, bottom: 0 }}>
          <Win x={20} y={20} w={CLOSE.w - 40} h={CLOSE.h - bandH - 40} title="desktop" lines={14} />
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

      {/*
        There was an "SHAppBarMessage" callout here. It is the honest name of the API and it
        means nothing whatsoever to the person this video is for — a Win32 message name in a
        thirty-second explainer is showing off, not explaining. The comparison to the taskbar
        does the same work in words anyone already knows, and it lives in the line now.
      */}
      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ────────────────────────────────────────────────────────────────────── 7. the payoff

export const ScenePayoff: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const bandH = bandFor(CLOSE.w);

  // A window maximizes -- and stops.
  const grow = interpolate(frame, [4, 24], [0, 1], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 4),
  });

  const wx = interpolate(grow, [0, 1], [110, 0]);
  const wy = interpolate(grow, [0, 1], [430, bandH]);
  const ww = interpolate(grow, [0, 1], [250, CLOSE.w]);
  const wh = interpolate(grow, [0, 1], [260, CLOSE.h - bandH]);

  // Always evaluated. Gating the hook on `grow` would change the hook count between frames.
  const thud = ease(frame, 26, 8) * (grow > 0.98 ? 1 : 0);

  return (
    <Bg>
      <Monitor {...CLOSE} glow={C.accentGlow}>
        <Band height={bandH} />
        <Win x={wx} y={wy} w={ww} h={wh} title="maximized" lines={14} z={2} />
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

      <div style={{ position: 'absolute', left: 210, top: 350, width: 460 }}>
        {['Nothing covers it.', 'Nothing has to move.', 'It never takes focus.'].map((line, i) => (
          <div
            key={line}
            style={{
              fontFamily: F.display,
              fontSize: 38,
              fontWeight: 600,
              letterSpacing: -0.8,
              color: i === 0 ? C.ink : C.inkDim,
              marginBottom: 18,
              opacity: ease(frame, 8 + i * 7, 11),
            }}
          >
            {line}
          </div>
        ))}
      </div>

      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────────────── 8. what is in it

export const SceneContents: React.FC<Beat> = ({ text, sub }) => {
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

      {/* Labels over the cells they name, each dropping a tick onto the band. Positioned from
          the cell's own share of the band's width rather than by eye. */}
      {(
        [
          [0.115, 'Live weather', 12],
          [0.33, 'Processor', 19],
          [0.51, 'Graphics', 25],
          [0.69, 'Memory', 31],
          [0.885, 'Ambient', 37],
        ] as const
      ).map(([at, label, delay]) => {
        const a = ease(frame, delay, 16);
        return (
          <div key={label} style={{ position: 'absolute', left: 110 + 1700 * at, top: 160, opacity: a }}>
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
                height: 62 * a,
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
          opacity: ease(frame, 30, 13),
        }}
      >
        Temperatures · fan speeds · clock rates · disk · network
      </div>

      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ─────────────────────────────────────────────────────────────────── 9. write your own

export const SceneExtend: React.FC<Beat> = ({ text, sub }) => {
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
            <div key={i} style={{ opacity: ease(frame, 8 + i * 6, 10) }}>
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
          opacity: ease(frame, 30, 13),
        }}
      >
        Ten of them ship with it. Copy the closest one.
      </div>

      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ──────────────────────────────────────────────────────────────────────── 10. the close

export const SceneClose: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const t = useIn(0, 26);
  const bandH = bandFor(PIVOT.w);

  return (
    <Bg>
      {/* Pulls back out to the whole desk. The band has been the subject for three scenes;
          this is where it goes back to being one strip of one screen, which is the point. */}
      <div style={{ opacity: t, ...push(frame, 1.105, 1.0, 70) }}>
        <Work />
        <Monitor {...desk.pivot} glow={C.accentGlow}>
          <Band height={bandH} />
          <div style={{ position: 'absolute', top: bandH, left: 0, right: 0, bottom: 0 }}>
            <Win x={14} y={14} w={PIVOT.w - 28} h={PIVOT.h - bandH - 28} title="and this" lines={11} />
          </div>
        </Monitor>
      </div>

      <Headline text={text} sub={sub} />
    </Bg>
  );
};

// ────────────────────────────────────────────────────────────────────────── 11. the ask

export const SceneCta: React.FC<Beat> = ({ text, sub }) => {
  const logo = usePop(0, 130);
  const name = useIn(5, 14);
  const url = useIn(16, 16);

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
        <div style={{ fontFamily: F.text, fontSize: 30, color: C.inkDim, opacity: url, letterSpacing: 0.4 }}>
          Free · open source · never asks for administrator
        </div>
        <div style={{ marginTop: 10, fontFamily: F.mono, fontSize: 30, color: C.accent, opacity: url }}>
          github.com/slmnsrf/monitorly
        </div>
      </div>

      {/* No headline here. The end card *is* the line — printing "Monitorly" across the
          middle of the frame and again in the corner is the same word twice. */}
    </Bg>
  );
};

export const SCENES: Record<string, React.FC<Beat>> = {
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
