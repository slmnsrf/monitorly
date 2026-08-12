import React from 'react';
import { AbsoluteFill, Audio, Img, Sequence, staticFile, useCurrentFrame } from 'remotion';
import { Context, Desk } from './Contexts';
import { BandStrip, Bezel, PowerLed, Screen } from './Stage';
import {
  BOUNDARY,
  BoundaryLine,
  Cursor,
  Mechanism,
  Scrim,
  Statement,
  SysLabel,
} from './Type';
import { WindowFrame, type Win } from './Windows';
import {
  BANDL,
  C,
  clamp,
  ease,
  easeOut,
  FONT,
  mix,
  pulse,
  shake,
  slam,
  WORKL,
} from './theme';

// ---------------------------------------------------------------------------
// The timeline. 900 frames.
//
// The spine is one shot played twice. At T.rise1 a window is thrown up the screen and
// maximizes over the band, and the band is gone. At T.rise2 the identical window is
// thrown the identical way and maximizes to the work area instead — because by then
// Windows has been told the screen ends at the boundary. Same window, same throw,
// different rectangle. Everything else is setup or consequence.
//
// Three z-states, in order, because they are the argument:
//   under   — buried by whatever you open      (act 1)
//   over    — always on top, and in the way    (act 2)
//   neither — the screen simply ends there     (act 4 onward)
// ---------------------------------------------------------------------------

const T = {
  hair: 8,
  bandIn: 16,
  deskIn: 26,

  rise1: 72,
  bury: 98,
  pile2: 128,
  pile3: 146,
  pile4: 164,
  card1: 168,
  clear1: 198,

  win5: 214,
  onTop: 232,
  cursor: 240,
  deadClick: 262,
  shove: 268,
  card2: 296,

  cut: 330,
  card3: 342,
  mech: 358,
  ignite: 386,

  rise2: 402,
  stop: 428,

  tiles: 452,
  altTab: 506,
  focus: 556,
  sweep: 590,

  hold: 606,
  settle: 748,
  end: 778,
  dissolve: 850,
};

/**
 * Every cut in the hold, precomputed. The gap shortens from eleven frames to five, so
 * the montage tightens as it goes — and the sound can land a tick on each one, which is
 * what makes the acceleration audible rather than merely visible.
 */
const HOLD_CUTS: number[] = (() => {
  const out: number[] = [];
  let t = T.hold;
  // Stop short of the settle: a cut with four frames left to run is a flash, not a shot.
  while (t < T.settle - 4) {
    out.push(t);
    t += Math.max(5, Math.round(11 - 6 * ((t - T.hold) / (T.settle - T.hold))));
  }
  return out;
})();

// The window that gets thrown, twice. Identical both times — that is the whole point.
const HERO: Win = {
  x: 0,
  y: 0,
  w: BANDL.w,
  h: 940,
  title: 'main.ts — src',
  kind: 'code',
  seed: 4,
  maximized: true,
};

const PILE: Win[] = [
  { x: 210, y: 118, w: 1020, h: 600, title: 'Q3-forecast.xlsx', kind: 'sheet', seed: 19 },
  { x: 640, y: 300, w: 940, h: 560, title: 'Downloads', kind: 'files', seed: 33 },
  { x: 90, y: 430, w: 780, h: 460, title: 'Terminal', kind: 'term', seed: 51 },
];

const TILES: Win[] = [
  { x: 0, y: WORKL.y, w: 576, h: 342, title: 'Notes', kind: 'term', seed: 7 },
  { x: 576, y: WORKL.y, w: 576, h: 342, title: 'Metrics', kind: 'chart', seed: 12 },
  { x: 1152, y: WORKL.y, w: 576, h: 342, title: 'Library', kind: 'files', seed: 23 },
  { x: 0, y: WORKL.y + 342, w: 576, h: 342, title: 'Q3.xlsx', kind: 'sheet', seed: 44 },
  { x: 576, y: WORKL.y + 342, w: 576, h: 342, title: 'Preview', kind: 'media', seed: 61 },
  { x: 1152, y: WORKL.y + 342, w: 576, h: 342, title: 'Docs', kind: 'browser', seed: 71 },
];

const TILE_FROM: Array<[number, number]> = [
  [-760, 0],
  [0, 760],
  [760, 0],
  [-760, 300],
  [0, -900],
  [760, 300],
];

export const Artifact: React.FC = () => {
  const f = useCurrentFrame();

  // ---- global ------------------------------------------------------------
  const bandOn = ease(f, T.bandIn, 22);

  // The z-flip. Until "always on top" is switched on at T.onTop the band sits under the
  // window stack and anything you open buries it. Same pixels, same rect, either way —
  // which is exactly why the handover is invisible and the behaviour is not.
  const bandOver = f >= T.onTop ? 1 : 0;

  const blackout = f >= T.cut ? 1 - ease(f, T.ignite, 16) : 0;
  const dissolve = ease(f, T.dissolve, 40);

  // Impact shake — the world takes it, the band never does.
  const sx = shake(f, T.stop, 9) + shake(f, T.bury, 4, 6);
  const sy =
    shake(f, T.stop, 6, 7) +
    TILES.reduce((a, _, i) => a + shake(f, T.tiles + i * 8, 2.6, 4), 0);
  const worldT = `translate(${sx.toFixed(2)}px, ${sy.toFixed(2)}px)`;

  // Light on the wall behind: cold grey while the band is losing, blue once it isn't.
  const won = ease(f, T.ignite, 40);
  const glow = `rgba(${Math.round(mix(58, 46, won))},${Math.round(
    mix(66, 100, won)
  )},${Math.round(mix(86, 175, won))},${(0.13 + 0.1 * won).toFixed(3)})`;

  // ---- act 1: buried ------------------------------------------------------
  const riseA = easeOut(f, T.rise1, 26);
  const heroY1 = (1 - riseA) * 960;
  const act1On = f >= T.rise1 && f < T.clear1 + 14 ? 1 - ease(f, T.clear1, 12) : 0;

  // ---- act 2: always on top ----------------------------------------------
  // It opens the way anything opens — by arriving, not by fading in — so that the strip
  // going dark under it is a thing that happens rather than a thing that was always so.
  const w5In = ease(f, T.win5, 6);
  const w5Rise = easeOut(f, T.win5, 14);
  const shoveY = (1 - w5Rise) * 300 + ease(f, T.shove, 16) * 306;
  const act2On = f >= T.win5 ? 1 - ease(f, T.cut - 8, 8) : 0;
  const curT = ease(f, T.cursor, 24);
  const curX = mix(1150, 1666, curT);
  const curY = mix(628, 16, curT);
  const clickRing = pulse(f, T.deadClick, 2, 1, 13);

  // ---- act 4: the repeat --------------------------------------------------
  const riseB = easeOut(f, T.rise2, 26);
  const heroY2 = WORKL.y + (1 - riseB) * 960;
  const act4On = f >= T.rise2 ? 1 - ease(f, T.sweep, 12) : 0;
  const flare = pulse(f, T.stop, 1, 4, 18);

  // ---- act 5 --------------------------------------------------------------
  const tabIn = pulse(f, T.altTab, 9, 24, 10);
  const focusRing = pulse(f, T.focus, 3, 2, 17);
  const focusCur = ease(f, T.focus - 18, 18) * (1 - ease(f, T.focus + 30, 10));

  // ---- act 6 --------------------------------------------------------------
  const inHold = f >= T.hold && f < T.end - 6;
  const ctxIndex = ctxAt(f);

  // ---- act 7 --------------------------------------------------------------
  const endIn = ease(f, T.end, 26);

  // the lit boundary: ignites at the turn, holds quietly through the montage
  const lineO =
    clamp(
      ease(f, T.ignite, 16) *
        (1 - 0.6 * ease(f, T.hold, 26) * (1 - ease(f, T.end, 22))) +
        flare
    ) *
    (1 - dissolve);

  return (
    <AbsoluteFill style={{ background: C.void }}>
      <Bezel
        glow={glow}
        glowStrength={(1 - blackout * 0.85) * (1 - dissolve)}
        plate={1 - dissolve}
      />

      <Screen>
        {/* ------------ world, below the band ------------ */}
        <div style={{ position: 'absolute', inset: 0, transform: worldT }}>
          <div style={{ position: 'absolute', inset: -26, opacity: 1 - blackout }}>
            <Desk
              lit={ease(f, T.deskIn, 30) * (inHold ? 0 : 1) * (1 - dissolve)}
            />
          </div>

          {inHold ? (
            <div
              style={{
                position: 'absolute',
                left: -26,
                top: WORKL.y - 26,
                width: WORKL.w + 52,
                height: WORKL.h + 52,
                overflow: 'hidden',
              }}
            >
              <Context i={ctxIndex} />
            </div>
          ) : null}

          {/* act 4 — the same throw, stopped by the boundary */}
          {act4On > 0 ? (
            <div style={{ opacity: act4On }}>
              <WindowFrame win={{ ...HERO, y: heroY2, h: WORKL.h }} />
            </div>
          ) : null}

          {/* act 5 — the tile storm; every one of them under the same ceiling */}
          {f >= T.tiles && f < T.sweep + 22
            ? TILES.map((t, i) => {
                const a = slam(f, T.tiles + i * 8, 13);
                const out = ease(f, T.sweep + i * 2, 14);
                return (
                  <div
                    key={i}
                    style={{
                      transform: `translate(${(1 - a) * TILE_FROM[i][0]}px, ${
                        (1 - a) * TILE_FROM[i][1] + out * 800
                      }px)`,
                      opacity: 1 - out * 0.5,
                    }}
                  >
                    <WindowFrame win={t} dim={i === 1 ? 0 : 1} />
                  </div>
                );
              })
            : null}
        </div>

        {/* ------------ the band, underneath ------------ */}
        <BandStrip opacity={bandOn * (1 - bandOver)} />
        <BoundaryLine
          o={(1 - bandOver) * ease(f, T.hair, 16) * (f < T.bury ? 0.42 : 0)}
          grow={ease(f, T.hair, 20)}
        />

        {/* ------------ world, above the band (acts 1 and 2) ------------ */}
        <div style={{ position: 'absolute', inset: 0, transform: worldT }}>
          {act1On > 0 ? (
            <>
              <div style={{ opacity: act1On }}>
                <WindowFrame win={{ ...HERO, y: heroY1 }} dim={f > T.pile2 ? 1 : 0} />
              </div>
              {PILE.map((p, i) => {
                const at = [T.pile2, T.pile3, T.pile4][i];
                if (f < at) return null;
                const a = easeOut(f, at, 14);
                return (
                  <div
                    key={i}
                    style={{
                      opacity: act1On * a,
                      transform: `translate(${(1 - a) * (i % 2 ? -260 : 300)}px, ${
                        (1 - a) * 70
                      }px)`,
                    }}
                  >
                    <WindowFrame win={p} dim={i < 2 ? 1 : 0} />
                  </div>
                );
              })}
            </>
          ) : null}

          {/* act 2 — it opens over the band like anything else, and for eighteen
              frames you can see its title bar. Then the strip is pinned on top. */}
          {act2On > 0 ? (
            <div style={{ opacity: w5In * act2On }}>
              <WindowFrame
                win={{ ...HERO, y: shoveY, title: 'Downloads', kind: 'files', seed: 88 }}
              />
            </div>
          ) : null}
        </div>

        {/* ------------ the band, on top ------------ */}
        <BandStrip opacity={bandOn * bandOver} />

        {/* act 2 — the click that goes nowhere */}
        {act2On > 0 ? (
          <>
            <SysLabel
              text="Always on top  ✓"
              x={1268}
              y={BOUNDARY + 30}
              o={
                ease(f, T.onTop, 12) * act2On * (1 - ease(f, T.card2 - 12, 10))
              }
              accent
            />
            <Cursor
              x={curX}
              y={curY}
              o={ease(f, T.cursor, 8) * act2On * (1 - ease(f, T.shove + 12, 10))}
            />
            <div
              style={{
                position: 'absolute',
                left: curX - 46,
                top: curY - 46,
                width: 96,
                height: 96,
                borderRadius: 999,
                border: `2px solid ${C.inkFaint}`,
                opacity: clickRing * 0.9,
                transform: `scale(${0.4 + clickRing * 0.9})`,
              }}
            />
          </>
        ) : null}

        {/* the boundary, lit — from the turn onward */}
        <BoundaryLine o={lineO} grow={ease(f, T.ignite, 22)} />

        {/* act 5 — Alt+Tab, and a click the band refuses to take */}
        {tabIn > 0.01 ? <AltTab o={tabIn} /> : null}
        {focusCur > 0.01 ? (
          <>
            <Cursor x={1286} y={132} o={focusCur} />
            <div
              style={{
                position: 'absolute',
                left: 1286 - 42,
                top: 132 - 42,
                width: 92,
                height: 92,
                borderRadius: 999,
                border: `2px solid ${C.blue}`,
                opacity: focusRing * 0.85,
                transform: `scale(${0.4 + focusRing})`,
              }}
            />
            <SysLabel
              text="clicked. focus did not move."
              x={1150}
              y={BOUNDARY + 34}
              o={pulse(f, T.focus, 6, 22, 10)}
              accent
            />
          </>
        ) : null}

        {/* ------------ statements ------------ */}
        <Scrim o={pulse(f, T.card1, 10, 18, 8) * 0.98} />
        <Statement
          text={'Covered.'}
          kicker="behind your windows"
          o={pulse(f, T.card1 + 3, 10, 16, 8)}
          rise={ease(f, T.card1 + 3, 18)}
        />

        <Scrim o={pulse(f, T.card2, 10, 16, 8) * 0.98} />
        <Statement
          text={'In the way.'}
          kicker="in front of your windows"
          o={pulse(f, T.card2 + 3, 10, 14, 8)}
          rise={ease(f, T.card2 + 3, 18)}
        />

        <Scrim o={blackout} />
        <Statement
          text={'Not a window.'}
          kicker="so monitorly is"
          o={pulse(f, T.card3, 12, 26, 10)}
          rise={ease(f, T.card3, 20)}
          size={158}
        />
        <Mechanism
          o={pulse(f, T.mech, 10, 16, 8)}
          lines={[
            'It registers a strip of the monitor as an AppBar —',
            'the same mechanism the taskbar uses. Windows then behaves',
            'as if the screen ends here.',
          ]}
        />

        {/* ------------ end card ------------ */}
        {f >= T.end - 8 ? <EndCard o={endIn} /> : null}
      </Screen>

      <PowerLed frame={f} on={(1 - blackout) * bandOn * (1 - dissolve)} />

      <Track frame={f} />
    </AbsoluteFill>
  );
};

// ---------------------------------------------------------------------------
// Sound. The percussion is the film: every hit is a window meeting the boundary, and
// the ticks through the montage are the cuts themselves, so the acceleration is heard
// before it is noticed. Nothing is narrated; there is nothing to narrate.
// ---------------------------------------------------------------------------

const fx = (name: string) => staticFile(`variants/artifact/${name}.mp3`);

/**
 * Music level, as a plain number evaluated against the composition frame by the caller.
 * Deliberately not the callback form of `volume`: combined with `trimBefore` it is not
 * obvious whether the callback is handed composition-relative or media-relative frames,
 * and a ninety-frame error would duck the bed three seconds early — over the wrong card.
 * Ducks hard for the turn, so the silence at the cut is a real silence.
 */
const bed = (n: number): number => {
  const inFade = Math.min(1, n / 26);
  const duck = n >= T.cut - 8 && n < T.rise2 - 6 ? 0.22 : 1;
  const smooth =
    n >= T.rise2 - 6 && n < T.rise2 + 14 ? 0.22 + 0.78 * ((n - (T.rise2 - 6)) / 20) : 1;
  const outFade = n > 860 ? Math.max(0, 1 - (n - 860) / 40) : 1;
  return 0.82 * inFade * duck * smooth * outFade;
};

const Hit: React.FC<{ at: number; name: string; vol: number; len?: number }> = ({
  at,
  name,
  vol,
  len = 50,
}) => (
  <Sequence from={at} durationInFrames={len}>
    <Audio src={fx(name)} volume={vol} />
  </Sequence>
);

const Track: React.FC<{ frame: number }> = ({ frame }) => (
  <>
    {/*
      The bed is trimmed three seconds in. Measured rather than guessed: that offset puts
      its quietest passage under the band arriving, drops it to almost nothing exactly
      where the window hits the boundary so the clack is naked, and lands its loudest bar
      in the middle of the montage instead of underneath the end card.
    */}
    <Audio src={fx('music')} volume={bed(frame)} trimBefore={90} />

    {/* act 1 — the burial */}
    <Hit at={T.rise1} name="whoosh" vol={0.3} len={40} />
    <Hit at={T.bury} name="bury" vol={0.62} len={44} />
    <Hit at={T.pile2} name="tick" vol={0.34} len={18} />
    <Hit at={T.pile3} name="tick" vol={0.3} len={18} />
    <Hit at={T.pile4} name="tick" vol={0.27} len={18} />

    {/* act 2 — a click that does nothing, and a window that has to move */}
    <Hit at={T.win5} name="whoosh" vol={0.2} len={40} />
    <Hit at={T.deadClick} name="dead" vol={0.42} len={22} />
    <Hit at={T.shove} name="whoosh" vol={0.17} len={40} />

    {/* the turn */}
    <Hit at={T.ignite} name="ignite" vol={0.5} len={46} />

    {/* act 4 — the same throw, stopped dead. Two samples on the same frame: the low
        mass underneath and the metallic latch on top. It has to be the hardest hit
        in the film, because it is the only frame where the whole idea lands at once. */}
    <Hit at={T.rise2} name="whoosh" vol={0.3} len={40} />
    <Hit at={T.stop} name="clack2" vol={0.92} len={64} />
    <Hit at={T.stop} name="clack" vol={0.5} len={50} />

    {/* act 5 — six windows, one ceiling */}
    {[0, 1, 2, 3, 4, 5].map((i) => (
      <Hit key={i} at={T.tiles + i * 8 + 10} name="tick" vol={0.42} len={18} />
    ))}
    <Hit at={T.altTab} name="tick" vol={0.32} len={18} />
    <Hit at={T.focus} name="dead" vol={0.38} len={22} />

    {/* the hold — one tick per cut; the montage tightens and so does the pulse */}
    {HOLD_CUTS.map((c, i) => (
      <Hit key={c} at={c} name="tick" vol={0.1 + 0.1 * (i / HOLD_CUTS.length)} len={16} />
    ))}

    {/* the landing. Five seconds of chord, started just before the montage stops so
        the resolve arrives with the last cut and carries the end card to the frame
        the file ends on — the bed itself has nothing left after 28 seconds. */}
    <Hit at={T.settle - 4} name="outro" vol={0.72} len={156} />
  </>
);

// ---------------------------------------------------------------------------

/** Which screen is behind the band. Pure. */
function ctxAt(f: number): number {
  if (f >= T.settle) return 21; // the calm one it settles on
  for (let i = HOLD_CUTS.length - 1; i >= 0; i -= 1) {
    if (f >= HOLD_CUTS[i]) return i;
  }
  return 0;
}

const TABS = ['Notes', 'Metrics', 'Library', 'Q3.xlsx', 'Preview', 'Docs'];

const AltTab: React.FC<{ o: number }> = ({ o }) => (
  <div
    style={{
      position: 'absolute',
      left: BANDL.w / 2 - 700,
      top: BOUNDARY + 118,
      width: 1400,
      padding: '34px 36px 30px',
      borderRadius: 14,
      background: 'rgba(13,15,20,0.97)',
      border: `1px solid ${C.winEdge}`,
      boxShadow: '0 46px 110px rgba(0,0,0,0.75)',
      opacity: o,
    }}
  >
    <div style={{ display: 'flex', gap: 20 }}>
      {TABS.map((t, i) => (
        <div key={t} style={{ flex: 1 }}>
          <div
            style={{
              height: 150,
              borderRadius: 7,
              overflow: 'hidden',
              background: '#14171F',
              border: `2px solid ${i === 1 ? C.blue : '#20242E'}`,
            }}
          >
            <div style={{ height: 20, background: '#232833' }} />
            <div style={{ padding: 14 }}>
              {[0, 1, 2, 3].map((k) => (
                <div
                  key={k}
                  style={{
                    height: 7,
                    borderRadius: 4,
                    background: '#2B3140',
                    marginBottom: 11,
                    width: `${86 - k * 17}%`,
                  }}
                />
              ))}
            </div>
          </div>
          <div
            style={{
              marginTop: 13,
              fontFamily: FONT.ui,
              fontSize: 18,
              color: i === 1 ? C.ink : C.inkDim,
              textAlign: 'center',
            }}
          >
            {t}
          </div>
        </div>
      ))}
    </div>
    <div
      style={{
        marginTop: 28,
        display: 'flex',
        alignItems: 'baseline',
        gap: 22,
      }}
    >
      <div
        style={{
          fontFamily: FONT.display,
          fontWeight: 600,
          fontStretch: '75%',
          fontSize: 40,
          letterSpacing: 1,
          color: C.ink,
          textTransform: 'uppercase',
        }}
      >
        Alt + Tab
      </div>
      <div style={{ fontFamily: FONT.mono, fontSize: 21, color: C.blue }}>
        six windows — the band is not one of them
      </div>
    </div>
  </div>
);

const EndCard: React.FC<{ o: number }> = ({ o }) => (
  <div style={{ position: 'absolute', left: 96, top: BOUNDARY + 116, opacity: o }}>
    <div style={{ display: 'flex', alignItems: 'center', gap: 30 }}>
      <Img
        src={staticFile('shots/icon.png')}
        style={{ width: 104, height: 104, borderRadius: 22 }}
      />
      <div
        style={{
          fontFamily: FONT.display,
          fontWeight: 600,
          fontStretch: '75%',
          fontSize: 108,
          letterSpacing: -1,
          color: C.ink,
          lineHeight: 1,
        }}
      >
        Monitorly
      </div>
    </div>
    <div
      style={{
        marginTop: 34,
        fontFamily: FONT.ui,
        fontSize: 34,
        color: C.inkDim,
        letterSpacing: 0.2,
      }}
    >
      A permanent hardware monitor on the edge of your screen.
    </div>
    <div style={{ width: 660, height: 1, background: '#22262F', margin: '38px 0 30px' }} />
    <div style={{ display: 'flex', alignItems: 'center', gap: 36 }}>
      <div style={{ fontFamily: FONT.mono, fontSize: 28, color: C.blue }}>
        github.com/slmnsrf/monitorly
      </div>
      <div style={{ fontFamily: FONT.ui, fontSize: 23, color: C.inkFaint }}>
        Free and open source · MIT · never asks for administrator
      </div>
    </div>
  </div>
);
