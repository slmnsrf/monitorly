import React from 'react';
import { AbsoluteFill, Sequence, Audio, staticFile } from 'remotion';
import { useCurrentFrame } from 'remotion';
import { DISPLAY, MONO, PAPER, SCREEN, W, H, LINE_Y, RULE_H } from './theme';
import { Occluder, ease, arrive, outQuint, clamp01, noise } from './type';

// ===========================================================================
// TYPE ONLY
//
// The argument is that a window covers things because covering is what a
// window does, and that the answer is not a better window but a piece of
// screen the window manager is told to stop at.
//
// So: no pictures. Words do the covering — each one is drawn as a solid
// letter-shaped plane that eats whatever is behind it (see Occluder). The
// first half is paper, and on it a monitor readout is eaten alive by the
// sentence describing what is happening to it. Then a rule sweeps down,
// turns the page into a screen, and stops. After that the same words come
// back bigger and faster and every one of them is sliced flat where the
// rule is, while the readout underneath is never touched again.
// ===========================================================================

const WITH_AUDIO = true;

// ---- beats -----------------------------------------------------------------
const B = {
  readout: 0,
  bury: 80, // first word lands
  buryStep: 26, // one word every 0.87s
  pin: 290, // the readout comes to the front
  fight: 326, // z-order flicker
  wipe: 396,
  wipeDur: 30,
  strip: 418, // the strip is real (it builds behind the last of the page)
  thesis: 434,
  flurry: 542,
  flurryStep: 17,
  payoff: 636,
  payoffStep: 46,
  clear: 786,
  card: 800,
  end: 900,
};

// ---- the sentence that does the burying ------------------------------------
type Slab = { t: string; x: number; y: number; s: number };

// A cascade, the way Windows itself cascades. Each word lands lower and to the
// right of the last, and between them they take the whole width of the readout.
const BURY: Slab[] = [
  { t: 'THE', x: 104, y: 140, s: 185 },
  { t: 'FIRST', x: 452, y: 246, s: 205 },
  { t: 'WINDOW', x: 700, y: 352, s: 222 },
  { t: 'YOU', x: 104, y: 448, s: 245 },
  { t: 'OPEN', x: 560, y: 520, s: 240 },
  { t: 'BURIES', x: 1150, y: 470, s: 170 },
  { t: 'IT', x: 1382, y: 688, s: 340 },
];

// ---- the same words, back, and now they cannot get through -----------------
// Set low on purpose: the rule cuts every one of them off flat. They arrive one
// at a time and each covers the last, the way a maximizing window does — only
// two are ever on screen, or the pile turns to noise.
// Each one is set to very nearly the width of the frame, because that is what
// maximizing is, and each one is cut off flat where the rule is.
const FLURRY: Slab[] = [
  { t: 'THE', x: 50, y: 355, s: 800 },
  { t: 'WINDOW', x: 54, y: 630, s: 400 },
  { t: 'YOU', x: 70, y: 369, s: 780 },
  { t: 'OPEN', x: 84, y: 506, s: 580 },
  { t: 'FIRST', x: 70, y: 561, s: 500 },
];

const PAYOFF: Slab[] = [
  { t: 'NOTHING', x: 96, y: 236, s: 264 },
  { t: 'COVERS', x: 556, y: 462, s: 280 },
  { t: 'IT', x: 1256, y: 664, s: 440 },
];

// ---- the quiet voice -------------------------------------------------------
type Cap = { from: number; to: number; t: string };

const PAPER_CAPS: Cap[] = [
  { from: 14, to: 84, t: 'you put a hardware monitor on your second screen.' },
  { from: 290, to: 330, t: 'so you pin it on top instead —' },
  { from: 338, to: 392, t: 'and now it is in the way of everything.' },
];

// After the turn the quiet voice moves above the rule, where it stays.
const SCREEN_CAPS: Cap[] = [
  { from: 478, to: 528, t: 'a strip of the monitor, registered as a Windows AppBar — the mechanism the taskbar uses.' },
  { from: 504, to: 528, t: 'Windows then behaves as if the screen ends at the line.' },
  { from: 548, to: 630, t: 'maximized windows stop at the line.' },
];
// Act three is bottom-anchored: everything gathers just above the rule and the
// top of the frame is left empty, because that emptiness is the product.
const SCREEN_CAP_Y = [774, 828, 168];

// ===========================================================================
// The readout. Cascadia Mono, tabular, ticking on a sensor poll rather than
// every frame, because that is how a real one behaves.
// ===========================================================================

const tick = (frame: number) => Math.floor(frame / 7);

const readings = (frame: number) => {
  const t = tick(frame);
  return {
    cpuT: Math.round(50 + noise(t, 1.7) * 1.6),
    cpuL: (10 + noise(t, 3.2) * 4.4).toFixed(1),
    cpuC: (4.32 + noise(t, 5.5) * 0.16).toFixed(2),
    gpuT: Math.round(51 + noise(t, 8.1) * 1.4),
    gpuL: (7 + noise(t, 2.4) * 3.1).toFixed(1),
    gpuC: Math.round(1860 + noise(t, 6.6) * 55),
    mem: (21.2 + noise(t, 4.4) * 0.35).toFixed(1),
    wx: (32.6 + noise(t, 9.3) * 0.15).toFixed(1),
  };
};

const Cell: React.FC<{
  x: number;
  label: string;
  ink: string;
  soft: string;
  big: string;
  bigSize: number;
  unit?: string;
  sub?: string;
  sup?: string;
  bigColour?: string;
  op?: number;
}> = ({ x, label, ink, soft, big, bigSize, unit, sub, sup, bigColour, op = 1 }) => (
  <div style={{ position: 'absolute', left: x, top: 0, whiteSpace: 'pre', opacity: op }}>
    <div
      style={{
        fontFamily: MONO,
        fontSize: bigSize * 0.2,
        letterSpacing: '0.22em',
        color: soft,
        marginBottom: bigSize * 0.14,
      }}
    >
      {label}
    </div>
    {sup ? (
      <div
        style={{
          fontFamily: MONO,
          fontSize: bigSize * 0.28,
          color: soft,
          position: 'absolute',
          right: 0,
          top: 0,
        }}
      >
        {sup}
      </div>
    ) : null}
    <div style={{ fontFamily: MONO, fontSize: bigSize, color: bigColour ?? ink, lineHeight: 1 }}>
      {big}
      {unit ? <span style={{ fontSize: bigSize * 0.34, color: soft }}>{unit}</span> : null}
    </div>
    {sub ? (
      <div style={{ fontFamily: MONO, fontSize: bigSize * 0.24, color: soft, marginTop: bigSize * 0.16 }}>
        {sub}
      </div>
    ) : null}
  </div>
);

// The readout as it is in act one: big, alone, and about to be eaten.
const PaperReadout: React.FC<{ frame: number; knock: boolean }> = ({ frame, knock }) => {
  const r = readings(frame);
  // It builds itself a cell at a time, the way the band does when it starts.
  // The first cell is simply there; the rest arrive after it.
  const c = (i: number) => (i === 0 ? 1 : ease(frame, i * 6, 10));
  const inner = (
    <div style={{ position: 'relative', width: W, height: 286 }}>
      <Cell op={c(0)} x={104} label="İZMIR" ink={PAPER.ink} soft={PAPER.soft} big={r.wx} bigSize={138} unit="°" sub="MAINLY CLEAR" />
      <Cell op={c(1)} x={560} label="CPU" ink={PAPER.ink} soft={PAPER.soft} big={r.cpuL} bigSize={138} unit="%" sub={`${r.cpuC} GHz`} sup={`${r.cpuT}°`} />
      <Cell op={c(2)} x={1010} label="GPU" ink={PAPER.ink} soft={PAPER.soft} big={r.gpuL} bigSize={138} unit="%" sub={`${r.gpuC} MHz`} sup={`${r.gpuT}°`} />
      <Cell op={c(3)} x={1450} label="MEMORY" ink={PAPER.ink} soft={PAPER.soft} big={r.mem} bigSize={138} unit=" / 32" sub="DISK 4% · NET 1.2 MB/S" />
    </div>
  );

  // When it is pinned to the front it stops being a passive thing on the page
  // and starts covering, so it grows a knockout of its own.
  if (!knock) return inner;
  return (
    <div style={{ position: 'relative' }}>
      <div
        aria-hidden
        style={{
          position: 'absolute',
          inset: 0,
          color: PAPER.bg,
          WebkitTextStrokeWidth: 27,
          WebkitTextStrokeColor: PAPER.bg,
        }}
      >
        {inner}
      </div>
      <div style={{ position: 'relative' }}>{inner}</div>
    </div>
  );
};

// ===========================================================================
// PAPER — acts one and two
// ===========================================================================

const PaperWorld: React.FC<{ frame: number }> = ({ frame }) => {
  // In act two the readout is pinned in front, and for a moment neither it nor
  // the words can hold the front: the z-order flickers and both lose.
  const flicker = frame >= B.fight && frame < B.fight + 22 ? Math.floor((frame - B.fight) / 3) % 2 === 1 : false;
  const pinned = frame >= B.pin && !flicker;

  // The cells bring themselves in; the band rules follow them.
  const fade = ease(frame, 3, 16);

  return (
    <AbsoluteFill style={{ backgroundColor: PAPER.bg }}>
      {/* the quiet voice */}
      {PAPER_CAPS.map((c) => (
        <div
          key={c.t}
          style={{
            position: 'absolute',
            left: 104,
            top: 96,
            fontFamily: MONO,
            fontSize: 31,
            color: PAPER.soft,
            opacity: clamp01(ease(frame, c.from, 12) - ease(frame, c.to, 8)),
            zIndex: 400,
          }}
        >
          {c.t}
        </div>
      ))}

      {/* Two hairlines make it a band rather than a line of text — and they are
          the pair the blue rule and the bottom of the frame become later. */}
      {[418, 716].map((y) => (
        <div
          key={y}
          style={{
            position: 'absolute',
            left: 0,
            top: y,
            width: W,
            height: 2,
            backgroundColor: PAPER.soft,
            opacity: fade * 0.5,
            zIndex: 8,
          }}
        />
      ))}

      {/* the readout */}
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: 442,
          zIndex: pinned ? 200 : 10,
        }}
      >
        <PaperReadout frame={frame} knock={pinned} />
      </div>

      {/* the sentence, arriving one opaque word at a time */}
      {BURY.map((w, i) => {
        const at = B.bury + i * B.buryStep;
        const p = ease(frame, at, 7);
        if (p <= 0) return null;
        const s = 0.955 + 0.045 * outQuint(p);
        return (
          <div
            key={w.t + i}
            style={{
              position: 'absolute',
              left: w.x,
              top: w.y,
              zIndex: 20 + i,
              fontFamily: DISPLAY,
              fontSize: w.s,
              lineHeight: 1,
              letterSpacing: '-0.035em',
              color: PAPER.ink,
              transform: `scale(${s})`,
              transformOrigin: 'left top',
            }}
          >
            <Occluder knockout={PAPER.bg} halo={Math.round(w.s * 0.085)}>
              {w.t}
            </Occluder>
          </div>
        );
      })}
    </AbsoluteFill>
  );
};

// ===========================================================================
// SCREEN — the strip, and everything that fails to cross it
// ===========================================================================

const dots = Array.from({ length: 46 }, (_, i) => ({
  x: 1180 + ((i * 137) % 700),
  y: 8 + ((i * 61) % 148),
  seed: i * 1.7,
}));

const Strip: React.FC<{ frame: number; on: number }> = ({ frame, on }) => {
  const r = readings(frame);
  const a = ease(frame, on, 16);
  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: LINE_Y + RULE_H,
        width: W,
        height: H - LINE_Y - RULE_H,
        opacity: Math.min(1, a * 3),
      }}
    >
      {/* the ambient cell, made of full stops */}
      {dots.map((d, i) => (
        <div
          key={i}
          style={{
            position: 'absolute',
            left: d.x,
            top: d.y,
            fontFamily: MONO,
            fontSize: 22,
            lineHeight: 1,
            color: SCREEN.ink,
            opacity: 0.10 + 0.30 * (0.5 + 0.5 * Math.sin(frame * 0.06 + d.seed)),
          }}
        >
          ·
        </div>
      ))}
      <div style={{ position: 'absolute', left: 0, top: 26, width: W, height: 120 }}>
        <Cell op={ease(frame, on, 8)} x={104} label="İZMIR" ink={SCREEN.ink} soft={SCREEN.soft} big={r.wx} bigSize={62} unit="°" sub="MAINLY CLEAR" bigColour={SCREEN.warm} />
        <Cell op={ease(frame, on + 5, 8)} x={520} label="CPU" ink={SCREEN.ink} soft={SCREEN.soft} big={r.cpuL} bigSize={62} unit="%" sub={`${r.cpuC} GHz`} sup={`${r.cpuT}°`} />
        <Cell op={ease(frame, on + 10, 8)} x={840} label="GPU" ink={SCREEN.ink} soft={SCREEN.soft} big={r.gpuL} bigSize={62} unit="%" sub={`${r.gpuC} MHz`} sup={`${r.gpuT}°`} />
        <Cell op={ease(frame, on + 15, 8)} x={1160} label="MEMORY" ink={SCREEN.ink} soft={SCREEN.soft} big={r.mem} bigSize={62} unit=" / 32 GB" sub="DISK 4% · NET 1.2 MB/S" />
      </div>
    </div>
  );
};

// The claim, stated once, in the room the rule has just made.
const Thesis: React.FC<{ frame: number }> = ({ frame }) => {
  const out = ease(frame, 524, 10);
  const line = (t: string, y: number, at: number) => (
    <div
      key={t}
      style={{
        position: 'absolute',
        left: 104,
        top: y,
        fontFamily: DISPLAY,
        fontSize: 132,
        lineHeight: 1,
        letterSpacing: '-0.04em',
        color: SCREEN.ink,
        opacity: clamp01(ease(frame, at, 8) - out),
        transform: `translateX(${(1 - arrive(frame, at, 14)) * -26}px)`,
      }}
    >
      {t}
    </div>
  );
  return (
    <>
      {line('NOT A WINDOW.', 452, B.thesis)}
      {line('A RESERVED STRIP.', 596, B.thesis + 20)}
    </>
  );
};

const EndCard: React.FC<{ frame: number }> = ({ frame }) => {
  const a = ease(frame, B.card, 14);
  const b = ease(frame, B.card + 18, 16);
  const c = ease(frame, B.card + 34, 16);
  return (
    <div style={{ position: 'absolute', left: 0, top: 0, width: W, height: LINE_Y }}>
      <div
        style={{
          position: 'absolute',
          left: 104,
          top: 372,
          fontFamily: DISPLAY,
          fontSize: 272,
          lineHeight: 1,
          letterSpacing: '-0.05em',
          color: SCREEN.ink,
          opacity: a,
        }}
      >
        MONITORLY
      </div>
      <div
        style={{
          position: 'absolute',
          left: 112,
          top: 668,
          fontFamily: MONO,
          fontSize: 37,
          color: SCREEN.accent,
          opacity: b,
        }}
      >
        a permanent hardware monitor on the edge of your screen.
      </div>
      <div
        style={{
          position: 'absolute',
          left: 112,
          top: 742,
          fontFamily: MONO,
          fontSize: 29,
          color: SCREEN.soft,
          opacity: c,
        }}
      >
        github.com/slmnsrf/monitorly · free · open source · never asks for administrator
      </div>
    </div>
  );
};

const ScreenWorld: React.FC<{ frame: number }> = ({ frame }) => {
  const cleared = frame >= B.clear;
  return (
    <AbsoluteFill style={{ backgroundColor: SCREEN.bg }}>
      {/* Everything above the rule is clipped to it. Nothing crosses. */}
      <div style={{ position: 'absolute', left: 0, top: 0, width: W, height: LINE_Y, overflow: 'hidden' }}>
        {SCREEN_CAPS.map((c, i) => (
          <div
            key={c.t}
            style={{
              position: 'absolute',
              left: 108,
              top: SCREEN_CAP_Y[i],
              fontFamily: MONO,
              fontSize: 31,
              color: SCREEN.soft,
              opacity: clamp01(ease(frame, c.from, 12) - ease(frame, c.to, 10)),
              zIndex: 5,
            }}
          >
            {c.t}
          </div>
        ))}

        {frame >= B.thesis && frame < B.flurry ? <Thesis frame={frame} /> : null}

        {FLURRY.map((w, i) => {
          const at = B.flurry + i * B.flurryStep;
          const p = ease(frame, at, 6);
          // It maximizes: it is covered by the next one for a moment, then gone.
          if (p <= 0 || cleared || frame >= B.payoff || frame > at + B.flurryStep + 5) return null;
          const s = 0.87 + 0.13 * outQuint(ease(frame, at, 9));
          return (
            <div
              key={'f' + w.t + i}
              style={{
                position: 'absolute',
                left: w.x,
                top: w.y,
                zIndex: 20 + i,
                fontFamily: DISPLAY,
                fontSize: w.s,
                lineHeight: 1,
                letterSpacing: '-0.035em',
                color: SCREEN.ink,
                transform: `scale(${s})`,
                transformOrigin: 'left top',
              }}
            >
              <Occluder knockout={SCREEN.bg} halo={Math.round(w.s * 0.085)}>
                {w.t}
              </Occluder>
            </div>
          );
        })}

        {PAYOFF.map((w, i) => {
          const at = B.payoff + i * B.payoffStep;
          const p = ease(frame, at, 7);
          if (p <= 0 || cleared) return null;
          const s = 0.93 + 0.07 * outQuint(p);
          return (
            <div
              key={'p' + w.t + i}
              style={{
                position: 'absolute',
                left: w.x,
                top: w.y,
                zIndex: 40 + i,
                fontFamily: DISPLAY,
                fontSize: w.s,
                lineHeight: 1,
                letterSpacing: '-0.04em',
                color: SCREEN.ink,
                transform: `scale(${s})`,
                transformOrigin: 'left top',
              }}
            >
              <Occluder knockout={SCREEN.bg} halo={Math.round(w.s * 0.09)}>
                {w.t}
              </Occluder>
            </div>
          );
        })}

        {frame >= B.card ? <EndCard frame={frame} /> : null}
      </div>

      <Strip frame={frame} on={B.strip} />
    </AbsoluteFill>
  );
};

// ===========================================================================
// The rule. It arrives as the edge of the wipe that turns the page into a
// screen, and where it stops is where the screen now ends.
// ===========================================================================

// Accelerating, like a shutter coming down. The rule is the leading edge of the
// sweep, so paper is only ever *below* it — and the instant the edge reaches the
// strip, the last band of page goes with it. The screen is shorter from then on.
const wipeT = (frame: number) => ease(frame, B.wipe, B.wipeDur);
const wipeY = (frame: number) => LINE_Y * Math.pow(wipeT(frame), 1.6);
const paperTop = (frame: number) => (wipeT(frame) >= 1 ? H : wipeY(frame));

const AUDIO: { at: number; src: string; vol: number }[] = [
  ...BURY.map((_, i) => ({ at: B.bury + i * B.buryStep - 2, src: 'open', vol: 0.5 + i * 0.045 })),
  { at: B.pin - 2, src: 'open', vol: 0.85 },
  { at: B.fight - 1, src: 'flick', vol: 0.7 },
  { at: B.wipe - 3, src: 'sweep', vol: 0.9 },
  ...FLURRY.map((_, i) => ({ at: B.flurry + i * B.flurryStep - 2, src: 'open', vol: 0.55 })),
  ...PAYOFF.map((_, i) => ({ at: B.payoff + i * B.payoffStep - 3, src: 'slam', vol: 0.78 + i * 0.07 })),
  { at: B.card - 4, src: 'chime', vol: 0.5 },
];

// Every arrival that ends against the rule, so the rule can answer it.
const IMPACTS = [
  ...FLURRY.map((_, i) => B.flurry + i * B.flurryStep),
  ...PAYOFF.map((_, i) => B.payoff + i * B.payoffStep),
];

const ruleFlash = (frame: number) => {
  let f = 0;
  for (const t of IMPACTS) {
    const d = frame - t;
    if (d >= 0 && d < 5) f = Math.max(f, 1 - d / 5);
  }
  return f;
};

export const Film: React.FC = () => {
  const frame = useCurrentFrame();
  const ruleY = wipeY(frame);
  const ruleIn = frame >= B.wipe - 1;
  const hit = ruleFlash(frame);

  return (
    <AbsoluteFill style={{ backgroundColor: SCREEN.bg }}>
      <ScreenWorld frame={frame} />

      {/* the page, wiped away downward */}
      <AbsoluteFill style={{ clipPath: `inset(${paperTop(frame)}px 0 0 0)` }}>
        <PaperWorld frame={Math.min(frame, B.wipe)} />
      </AbsoluteFill>

      {/* the rule rides the wipe until the strip, then holds while the wipe
          carries on past it — which is the whole behaviour, in one object */}
      {ruleIn ? (
        <div
          style={{
            position: 'absolute',
            left: 0,
            top: ruleY - hit * 2,
            width: W,
            height: RULE_H + hit * 4,
            backgroundColor: SCREEN.accent,
            filter: hit > 0 ? `brightness(${1 + hit * 0.9})` : undefined,
          }}
        />
      ) : null}

      {WITH_AUDIO
        ? AUDIO.map((a, i) => (
            <Sequence key={i} from={Math.max(0, a.at)} durationInFrames={90}>
              <Audio src={staticFile(`variants/typeonly/${a.src}.mp3`)} volume={a.vol} />
            </Sequence>
          ))
        : null}
      {WITH_AUDIO ? (
        <Sequence from={0} durationInFrames={B.end}>
          <Audio
            src={staticFile('variants/typeonly/music.mp3')}
            volume={(f) => 0.5 * clamp01(f / 12) * clamp01((B.end - 4 - f) / 38)}
          />
        </Sequence>
      ) : null}
    </AbsoluteFill>
  );
};
