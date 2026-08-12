import React from 'react';
import { Img, staticFile, useCurrentFrame } from 'remotion';
import { Beat, Bg, Caption, Readout, Slab, ease, useIn, usePop } from './parts';
import { C, COND, F, H, LINE_Y, W } from './theme';

/**
 * The scenes, one per beat. The video frame is the monitor: there are no drawn desks and
 * no vector screens, only typography being subjected to — and then protected by — the
 * mechanics the app is about. Scenes that share furniture (the slabs, the readout, the
 * maximized window) place it at identical coordinates so the cuts between them read as one
 * continuous shot.
 *
 * The reserved strip itself is NOT rendered here. It lives in Root.tsx, outside the beat
 * sequences, because from the moment the line draws it belongs to no scene — nothing a
 * scene draws can cover it. The composition enforces the product's rule.
 */

// Where the giant readout lives in beats 1–3. Shared so the cuts are invisible.
const READOUT = { left: 150, top: 205 } as const;

// Where the two burying slabs end up in beat 2, and stay for beat 3.
const SLAB_A = { x: 520, y: 92, w: 1400, h: 952 } as const;
const SLAB_B = { x: -30, y: 150, w: 1260, h: 930 } as const;

/* ------------------------------------------------------------------ 1 · readout */

const SceneReadout: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const settle = ease(frame, 0, 40);

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          ...READOUT,
          transform: `scale(${1.025 - settle * 0.025})`,
          transformOrigin: 'left top',
          opacity: ease(frame, 0, 8),
        }}
      >
        <Readout frame={frame} />
      </div>
      <Caption text={text} sub={sub} delay={16} />
    </Bg>
  );
};

/* ------------------------------------------------------------------- 2 · buried */

const SceneBuried: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const inA = ease(frame, 8, 18);
  const inB = ease(frame, 36, 20);

  return (
    <Bg>
      <div style={{ position: 'absolute', ...READOUT, zIndex: 1 }}>
        <Readout frame={frame + 90} />
      </div>

      <Slab
        word="email"
        tone={C.slab2}
        z={2}
        x={SLAB_A.x + (1 - inA) * (W - SLAB_A.x + 40)}
        y={SLAB_A.y}
        w={SLAB_A.w}
        h={SLAB_A.h}
        wordSize={260}
      />
      <Slab
        word="browser"
        tone={C.slab1}
        z={3}
        x={SLAB_B.x - (1 - inB) * (SLAB_B.w + 60)}
        y={SLAB_B.y + (1 - inB) * 120}
        w={SLAB_B.w}
        h={SLAB_B.h}
        wordSize={250}
      />

      <Caption text={text} sub={sub} delay={14} />
    </Bg>
  );
};

/* ------------------------------------------------------------------- 3 · pinned */

const ScenePinned: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const pop = usePop(4, 26);

  // The z-order battle. You pin the monitor in front, a window comes back in front of it,
  // you put it in front again — and when it wins, it is sitting on your work.
  const panelInFront = frame < 38 || frame >= 50;

  return (
    <Bg>
      <Slab word="email" tone={C.slab2} z={2} {...SLAB_A} wordSize={260} />
      <Slab word="browser" tone={C.slab1} z={3} {...SLAB_B} wordSize={250} />

      <div
        style={{
          position: 'absolute',
          left: 210,
          top: 240,
          zIndex: panelInFront ? 10 : 2,
          opacity: ease(frame, 4, 8),
          transform: `scale(${0.62 * (0.9 + 0.1 * pop)})`,
          transformOrigin: 'left top',
        }}
      >
        <Readout frame={frame + 174} panel />
      </div>

      <Caption text={text} sub={sub} delay={8} />
    </Bg>
  );
};

/* ------------------------------------------------------------------- 4 · thesis */

const SceneThesis: React.FC<Beat> = ({ sub }) => {
  const frame = useCurrentFrame();
  const inWindows = ease(frame, 0, 16);
  const inOverlap = ease(frame, 10, 20);
  const inSub = ease(frame, 48, 16);

  const giant: React.CSSProperties = {
    ...COND,
    fontSize: 380,
    lineHeight: 0.86,
    letterSpacing: 2,
    whiteSpace: 'nowrap',
  };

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
          paddingBottom: 130,
        }}
      >
        {/* The word WINDOWS, as an outline — a frame with nothing inside, like a window. */}
        <div
          style={{
            ...giant,
            color: 'transparent',
            WebkitTextStroke: `3px ${C.ink}`,
            opacity: inWindows,
            transform: `translate(-110px, ${(1 - inWindows) * -30}px)`,
          }}
        >
          WINDOWS
        </div>

        {/* The word OVERLAP, doing it. The knockout copy underneath erases the outline
            where the solid letters cross it, so the occlusion is real, not implied. */}
        <div
          style={{
            position: 'relative',
            marginTop: -238,
            opacity: inOverlap,
            transform: `translateX(${110 + (1 - inOverlap) * 340}px)`,
          }}
        >
          <div
            style={{
              ...giant,
              position: 'absolute',
              inset: 0,
              color: C.bg,
              WebkitTextStroke: `18px ${C.bg}`,
            }}
          >
            OVERLAP
          </div>
          <div style={{ ...giant, position: 'relative', color: C.ink }}>OVERLAP</div>
        </div>

        <div
          style={{
            marginTop: 64,
            fontFamily: F.display,
            fontWeight: 300,
            fontSize: 42,
            color: C.inkDim,
            opacity: inSub,
            transform: `translateY(${(1 - inSub) * 14}px)`,
          }}
        >
          {sub}
        </div>
      </div>
    </Bg>
  );
};

/* --------------------------------------------------------------------- 5 · turn */

const SceneTurn: React.FC<Beat> = () => {
  const frame = useCurrentFrame();
  const strike = ease(frame, 34, 14);
  const dim = ease(frame, 46, 10);

  const words: Array<{ t: string; struck?: boolean }> = [
    { t: 'So' },
    { t: 'Monitorly' },
    { t: "isn't" },
    { t: 'a', struck: true },
    { t: 'window.', struck: true },
  ];

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          inset: 0,
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
          paddingBottom: 110,
        }}
      >
        <div
          style={{
            fontFamily: F.display,
            fontWeight: 600,
            fontSize: 116,
            letterSpacing: -1,
            whiteSpace: 'nowrap',
          }}
        >
          {words.map((word, i) => {
            const t = ease(frame, 2 + i * 4, 12);
            return (
              <span
                key={word.t}
                style={{
                  display: 'inline-block',
                  marginRight: '0.26em',
                  opacity: t * (word.struck ? 1 - dim * 0.55 : 1),
                  transform: `translateY(${(1 - t) * 24}px)`,
                  fontWeight: word.t === 'Monitorly' ? 700 : 600,
                  position: 'relative',
                }}
              >
                {word.t}
                {word.struck ? (
                  <span
                    style={{
                      position: 'absolute',
                      left: word.t === 'a' ? '-6%' : '-2%',
                      right: word.t === 'window.' ? '4%' : '-30%',
                      top: '54%',
                      height: 11,
                      background: C.accent,
                      boxShadow: `0 0 26px ${C.accentGlow}`,
                      transform: `scaleX(${strike})`,
                      transformOrigin: 'left center',
                    }}
                  />
                ) : null}
              </span>
            );
          })}
        </div>
      </div>
    </Bg>
  );
};

/* ------------------------------------------------------------------ 6 · reserve */

const SceneReserve: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const words = text.split(' ');
  const inSub = ease(frame, 46, 16);
  const inApi = ease(frame, 70, 14);

  return (
    <Bg>
      <div style={{ position: 'absolute', left: 150, top: 330 }}>
        <div
          style={{
            fontFamily: F.display,
            fontWeight: 600,
            fontSize: 96,
            letterSpacing: -1,
            whiteSpace: 'nowrap',
          }}
        >
          {words.map((word, i) => {
            const t = ease(frame, 6 + i * 4, 12);
            return (
              <span
                key={`${word}-${i}`}
                style={{
                  display: 'inline-block',
                  marginRight: '0.26em',
                  opacity: t,
                  transform: `translateY(${(1 - t) * 24}px)`,
                  color: word === 'reserves' ? C.accent : C.ink,
                }}
              >
                {word}
              </span>
            );
          })}
        </div>
        <div
          style={{
            marginTop: 30,
            fontFamily: F.display,
            fontWeight: 300,
            fontSize: 44,
            color: C.inkDim,
            opacity: inSub,
            transform: `translateY(${(1 - inSub) * 14}px)`,
          }}
        >
          {sub}
        </div>
      </div>

      {/* For the developers in the audience: the actual call. */}
      <div
        style={{
          position: 'absolute',
          right: 64,
          top: LINE_Y - 52,
          fontFamily: F.mono,
          fontSize: 27,
          color: C.accent,
          opacity: inApi * 0.8,
        }}
      >
        SHAppBarMessage · ABM_NEW
      </div>
    </Bg>
  );
};

/* -------------------------------------------------------------------- 7 · slams */

/** One window maximizing: full-size slab zooming from a small rect to fill everything
 *  above the line, stopping dead. `at` is the frame the growth starts; impact is at+8. */
const Maximizing: React.FC<{
  at: number;
  from: { x: number; y: number; s: number };
  word: string;
  tone: string;
  z: number;
}> = ({ at, from, word, tone, z }) => {
  const frame = useCurrentFrame();
  const grow = ease(frame, at, 8);
  const appear = ease(frame, at - 8, 5);
  const impact = Math.max(0, 1 - (frame - (at + 8)) / 10);
  const flash = frame >= at + 8 ? impact : 0;

  if (frame < at - 8) return null;

  const x = from.x * (1 - grow);
  const y = from.y * (1 - grow);
  const s = from.s + (1 - from.s) * grow;

  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: 0,
        width: W,
        height: LINE_Y,
        zIndex: z,
        opacity: appear,
        transform: `translate(${x}px, ${y}px) scale(${s})`,
        transformOrigin: 'top left',
        filter: flash > 0 ? `brightness(${1 + flash * 0.09})` : undefined,
      }}
    >
      <Slab word={word} tone={tone} x={0} y={0} w={W} h={LINE_Y} wordSize={330} corner="tr" />
    </div>
  );
};

const SceneSlams: React.FC<Beat> = ({ text }) => (
  <Bg>
    <Maximizing at={14} from={{ x: 640, y: 250, s: 0.3 }} word="game" tone={C.slab3} z={2} />
    <Maximizing at={44} from={{ x: 220, y: 140, s: 0.34 }} word="spreadsheet" tone={C.slab2} z={3} />
    <Maximizing at={74} from={{ x: 950, y: 380, s: 0.28 }} word="code" tone={C.slab1} z={4} />
    <Caption text={text} delay={2} bottom={216} />
  </Bg>
);

/* ----------------------------------------------------------------- 8 · endshere */

const SceneEndsHere: React.FC<Beat> = ({ sub }) => {
  const frame = useCurrentFrame();
  const lines = ['Windows now behaves', 'as if the screen ends'];
  const land = ease(frame, 30, 10);
  const inSub = ease(frame, 52, 14);

  return (
    <Bg>
      {/* Beat 7's last window, exactly where it stopped. */}
      <Slab word="code" tone={C.slab1} x={0} y={0} w={W} h={LINE_Y} wordSize={330} z={1} corner="tr" />

      <div style={{ position: 'absolute', left: 150, top: 300, zIndex: 5 }}>
        {lines.map((line, li) => (
          <div
            key={line}
            style={{
              fontFamily: F.display,
              fontWeight: 350,
              fontSize: 96,
              letterSpacing: -1,
              lineHeight: 1.22,
              whiteSpace: 'nowrap',
            }}
          >
            {line.split(' ').map((word, wi) => {
              const t = ease(frame, 2 + li * 10 + wi * 3, 11);
              return (
                <span
                  key={`${word}-${wi}`}
                  style={{
                    display: 'inline-block',
                    marginRight: '0.27em',
                    opacity: t,
                    transform: `translateY(${(1 - t) * 20}px)`,
                    textShadow: '0 3px 26px rgba(0,0,0,0.7)',
                  }}
                >
                  {word}
                </span>
              );
            })}
          </div>
        ))}

        <div
          style={{
            marginTop: 34,
            fontFamily: F.display,
            fontWeight: 300,
            fontSize: 40,
            color: C.inkDim,
            opacity: inSub,
            transform: `translateY(${(1 - inSub) * 12}px)`,
          }}
        >
          {sub}
        </div>
      </div>

      {/* The word lands on the line the way the windows did. */}
      <div
        style={{
          position: 'absolute',
          left: 150,
          bottom: H - LINE_Y + 4,
          zIndex: 5,
          ...COND,
          fontSize: 230,
          lineHeight: 0.82,
          color: C.accent,
          opacity: land,
          transform: `translateY(${(1 - land) * -70}px)`,
          textShadow: `0 0 60px ${C.accentSoft}`,
        }}
      >
        HERE.
      </div>
    </Bg>
  );
};

/* ------------------------------------------------------------------- 9 · glance */

const GLANCE_ROWS: string[][] = [
  ['weather', 'CPU', 'GPU', 'memory'],
  ['disk', 'network', 'any JSON API'],
];

const SceneGlance: React.FC<Beat> = ({ text, sub }) => {
  const frame = useCurrentFrame();
  const lift = ease(frame, 0, 16);

  return (
    <Bg>
      {/* The maximized window from the previous beat gets out of the way — upward,
          because downward stopped being possible eleven seconds ago. */}
      <div style={{ position: 'absolute', inset: 0, transform: `translateY(${-lift * (LINE_Y + 60)}px)` }}>
        <Slab word="code" tone={C.slab1} x={0} y={0} w={W} h={LINE_Y} wordSize={330} z={1} corner="tr" />
      </div>

      <div
        style={{
          position: 'absolute',
          left: 150,
          top: 250,
          display: 'flex',
          flexDirection: 'column',
          gap: 46,
        }}
      >
        {GLANCE_ROWS.map((row, ri) => (
          <div key={ri} style={{ display: 'flex', gap: 78, alignItems: 'baseline' }}>
            {row.map((word, wi) => {
              const i = ri * 4 + wi;
              const t = ease(frame, 14 + i * 7, 12);
              return (
                <span
                  key={word}
                  style={{
                    ...COND,
                    fontSize: 146,
                    lineHeight: 1,
                    letterSpacing: 0,
                    color: i % 2 === 0 ? C.ink : C.inkDim,
                    opacity: t,
                    transform: `translateY(${(1 - t) * 26}px)`,
                    whiteSpace: 'nowrap',
                  }}
                >
                  {word}
                </span>
              );
            })}
          </div>
        ))}
      </div>

      <Caption text={text} sub={sub} delay={58} bottom={216} />
    </Bg>
  );
};

/* --------------------------------------------------------------------- 10 · cta */

const SceneCta: React.FC<Beat> = ({ text }) => {
  const frame = useCurrentFrame();
  const pop = usePop(4, 22);
  const inName = useIn(10, 14);
  const inTag = useIn(26, 14);
  const inUrl = useIn(40, 14);
  const inMeta = useIn(52, 14);

  return (
    <Bg>
      <div
        style={{
          position: 'absolute',
          inset: 0,
          bottom: 220,
          display: 'flex',
          flexDirection: 'column',
          alignItems: 'center',
          justifyContent: 'center',
          gap: 34,
        }}
      >
        <div style={{ display: 'flex', alignItems: 'center', gap: 46 }}>
          <Img
            src={staticFile('shots/icon.png')}
            style={{
              width: 168,
              height: 168,
              opacity: Math.min(1, pop * 1.4),
              transform: `scale(${0.7 + 0.3 * pop})`,
            }}
          />
          <div
            style={{
              fontFamily: F.display,
              fontWeight: 700,
              fontSize: 138,
              letterSpacing: -2,
              opacity: inName,
              transform: `translateY(${(1 - inName) * 18}px)`,
            }}
          >
            Monitorly
          </div>
        </div>

        <div
          style={{
            ...COND,
            fontSize: 70,
            letterSpacing: 2,
            color: C.accent,
            opacity: inTag,
            transform: `translateY(${(1 - inTag) * 14}px)`,
          }}
        >
          {text}
        </div>

        <div
          style={{
            marginTop: 12,
            fontFamily: F.mono,
            fontSize: 43,
            color: C.ink,
            opacity: inUrl,
          }}
        >
          github.com/slmnsrf/monitorly
        </div>

        <div
          style={{
            fontFamily: F.display,
            fontWeight: 300,
            fontSize: 32,
            letterSpacing: 1,
            color: C.inkDim,
            opacity: inMeta,
          }}
        >
          Free · Open source · MIT · Windows 10 & 11
        </div>
      </div>
    </Bg>
  );
};

export const SCENES: Record<string, React.FC<Beat>> = {
  readout: SceneReadout,
  buried: SceneBuried,
  pinned: ScenePinned,
  thesis: SceneThesis,
  turn: SceneTurn,
  reserve: SceneReserve,
  slams: SceneSlams,
  endshere: SceneEndsHere,
  glance: SceneGlance,
  cta: SceneCta,
};
