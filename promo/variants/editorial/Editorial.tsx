import React from 'react';
import {
  AbsoluteFill,
  Audio,
  Img,
  Sequence,
  staticFile,
  useCurrentFrame,
} from 'remotion';
import { C, F, GRID, H, W } from './theme';
import { ease, hold, inOut, inQ, mix, settle, snap, spike } from './ease';
import { BEAT, CUES } from './beats';
import * as T from './copy';

/* ------------------------------------------------------------------ paper */

const Paper: React.FC<{ f: number }> = ({ f }) => (
  <>
    <AbsoluteFill style={{ backgroundColor: C.paper }} />
    {/* the fold: two pages, so the light dips in the gutter */}
    <AbsoluteFill
      style={{
        background: `linear-gradient(to right,
          rgba(0,0,0,0) ${((GRID.fold - 150) / W) * 100}%,
          rgba(74,58,32,0.055) ${((GRID.fold - 34) / W) * 100}%,
          rgba(74,58,32,0.10) ${(GRID.fold / W) * 100}%,
          rgba(74,58,32,0.055) ${((GRID.fold + 34) / W) * 100}%,
          rgba(0,0,0,0) ${((GRID.fold + 150) / W) * 100}%)`,
      }}
    />
    {/* trim vignette — the sheet is lit, its edges are not */}
    <AbsoluteFill
      style={{
        background:
          'radial-gradient(120% 120% at 50% 42%, rgba(0,0,0,0) 55%, rgba(60,44,20,0.09) 100%)',
      }}
    />
    <AbsoluteFill
      style={{
        backgroundImage: `url(${staticFile('variants/editorial/grain.png')})`,
        backgroundRepeat: 'repeat',
        opacity: 0.5 + 0.12 * (1 - ease(f, 0, 20)),
      }}
    />
  </>
);

/* -------------------------------------------------------------- furniture */

const Furniture: React.FC<{ f: number }> = ({ f }) => {
  const a = ease(f, 6, 18);
  // A clean sequential swap, not a cross-fade: two different strings sharing
  // one origin cross-faded into each other legibly as a printing fault.
  const kOut = 1 - snap(f, 556, 12); // "SCREEN REAL ESTATE" leaves
  const kIn = ease(f, 572, 14); // "THE MECHANISM" arrives
  const ruleW = snap(f, 10, 26);
  return (
    <>
      {/* kicker, left */}
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: GRID.kickerY,
          fontFamily: F.mono,
          fontSize: 15,
          letterSpacing: 3.4,
          color: C.red,
          opacity: a,
        }}
      >
        <span style={{ opacity: kOut, position: 'absolute', left: 0, whiteSpace: 'nowrap' }}>
          {T.KICKER_1}
        </span>
        <span style={{ opacity: kIn, position: 'absolute', left: 0, whiteSpace: 'nowrap' }}>
          {T.KICKER_2}
        </span>
      </div>

      {/* section, right trim */}
      <div
        style={{
          position: 'absolute',
          right: GRID.margin,
          top: GRID.kickerY,
          fontFamily: F.mono,
          fontSize: 15,
          letterSpacing: 3.4,
          color: C.inkFaint,
          opacity: a * 0.9,
        }}
      >
        {T.FOLIO_SECTION}
      </div>

      {/* the hairline that opens the spread */}
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: GRID.ruleY,
          width: W - GRID.margin * 2,
          height: 1,
          backgroundColor: C.ink,
          opacity: 0.72,
          transform: `scaleX(${ruleW})`,
          transformOrigin: 'left center',
        }}
      />
    </>
  );
};

/* ------------------------------------------------------- left page, act 1 */

const StatementPage: React.FC<{ f: number }> = ({ f }) => {
  // present from the set until the clear
  const a = Math.min(1, ease(f, 20, 14)) * (1 - inOut(f, 416, 26));
  if (a <= 0.001) return null;

  return (
    <div style={{ position: 'absolute', left: 0, top: 0, opacity: a }}>
      {T.HEAD_1.map((line, i) => {
        const p = snap(f, 34 + i * 28, 20);
        return (
          <div
            key={line}
            style={{
              position: 'absolute',
              left: GRID.margin,
              top: GRID.headY + i * 140,
              width: GRID.L.w,
              fontFamily: F.banner,
              fontSize: 136,
              lineHeight: 1,
              color: C.ink,
              opacity: p,
              letterSpacing: mix(7, -1.4, p),
              transform: `translateY(${mix(20, 0, p)}px)`,
            }}
          >
            {line}
          </div>
        );
      })}

      {T.DECK_1.map((line, i) => (
        <div
          key={line}
          style={{
            position: 'absolute',
            left: GRID.margin,
            top: 466 + i * 47,
            width: GRID.L.w,
            fontFamily: F.display,
            fontStyle: 'italic',
            fontSize: 33,
            lineHeight: 1.42,
            color: C.inkSoft,
            opacity: ease(f, 118 + i * 9, 20),
          }}
        >
          {line}
        </div>
      ))}

      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: 646,
          width: 96,
          height: 3,
          backgroundColor: C.red,
          opacity: ease(f, 160, 16),
          transform: `scaleX(${snap(f, 160, 22)})`,
          transformOrigin: 'left center',
        }}
      />
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: 676,
          fontFamily: F.mono,
          fontSize: 14,
          letterSpacing: 2.6,
          color: C.inkFaint,
          opacity: ease(f, 176, 20),
          whiteSpace: 'nowrap',
        }}
      >
        {T.BYLINE}
      </div>
    </div>
  );
};

/* ------------------------------------------------------- left page, act 2 */

const MechanismPage: React.FC<{ f: number }> = ({ f }) => {
  // in at the turn, out as the sign-off takes its place
  const a = ease(f, 562, 20) * (1 - inOut(f, 780, 14));
  if (a <= 0.001) return null;

  return (
    <div style={{ position: 'absolute', left: 0, top: 0, opacity: a }}>
      {T.HEAD_2.map((line, i) => {
        const p = snap(f, 566 + i * 16, 22);
        return (
          <div
            key={line}
            style={{
              position: 'absolute',
              left: GRID.margin,
              top: GRID.headY + i * 140,
              width: GRID.L.w,
              fontFamily: F.banner,
              fontSize: 136,
              lineHeight: 1,
              color: C.ink,
              opacity: p,
              letterSpacing: mix(6, -1.4, p),
              transform: `translateY(${mix(16, 0, p)}px)`,
            }}
          >
            {line}
          </div>
        );
      })}

      {T.DECK_2.map((line, i) => (
        <div
          key={line}
          style={{
            position: 'absolute',
            left: GRID.margin,
            top: 466 + i * 45,
            width: GRID.L.w,
            fontFamily: F.display,
            fontStyle: 'italic',
            fontSize: 31,
            lineHeight: 1.42,
            color: C.inkSoft,
            opacity: ease(f, 620 + i * 10, 20),
          }}
        >
          {line}
        </div>
      ))}

      {/* the caption that names the idea */}
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: 638,
          opacity: ease(f, 654, 22),
        }}
      >
        <div
          style={{
            width: 96,
            height: 3,
            backgroundColor: C.red,
            marginBottom: 16,
          }}
        />
        <div
          style={{
            fontFamily: F.mono,
            fontSize: 15,
            letterSpacing: 3.4,
            color: C.red,
            marginBottom: 10,
          }}
        >
          {T.FOLIO_CAP_TITLE}
        </div>
        {T.FOLIO_CAP.map((line) => (
          <div
            key={line}
            style={{
              fontFamily: F.small,
              fontSize: 25,
              lineHeight: 1.44,
              color: C.inkSoft,
              width: GRID.L.w,
            }}
          >
            {line}
          </div>
        ))}
      </div>
    </div>
  );
};

/* ----------------------------------------------------------- body columns */

/**
 * Pure: opacity + lift for one body line. Handles every phase of the film,
 * so no hook is ever called inside the .map that renders the setting.
 */
const lineState = (i: number, f: number, colDelay: number) => {
  const setIn = ease(f, 134 + colDelay + i * 1.4, 13);
  const sweptOff = 1 - inOut(f, 424, 24);
  const act1 = setIn * sweptOff;

  const backOn = ease(f, 558, 20);
  // The last five line-slots give way, bottom line first, and they are GONE
  // before the rule sweeps far enough right to reach them — otherwise the rule
  // crosses live body text, which reads as a printing fault, not as reflow.
  const lifts = i >= GRID.linesAct2;
  const liftP = lifts ? inOut(f, 598 + (GRID.linesAct1 - 1 - i) * 2, 18) : 0;
  const dimmed = 1 - 0.6 * ease(f, 794, 28);
  const act2 = backOn * (1 - liftP) * dimmed;

  return { o: Math.max(act1, act2), dy: -14 * liftP };
};

const Columns: React.FC<{ f: number }> = ({ f }) => {
  const cols = [T.COL_A, T.COL_B];
  return (
    <>
      {cols.map((lines, ci) => (
        <div key={ci}>
          {lines.map((line, i) => {
            const s = lineState(i, f, ci * 14);
            if (s.o <= 0.004 || line === '') return null;
            return (
              <div
                key={`${ci}-${i}`}
                style={{
                  position: 'absolute',
                  left: GRID.R.x + ci * (GRID.colW + GRID.colGap),
                  top: GRID.bodyTop + i * GRID.lh,
                  width: GRID.colW,
                  fontFamily: F.text,
                  fontSize: 20,
                  lineHeight: `${GRID.lh}px`,
                  color: C.ink,
                  opacity: s.o,
                  transform: `translateY(${s.dy}px)`,
                  whiteSpace: 'nowrap',
                }}
              >
                {line}
              </div>
            );
          })}
        </div>
      ))}
    </>
  );
};

/* ------------------------------------------------------------ window slab */

/** Title bar + a suggestion of content, so a slab reads as a window and not a blank. */
const SlabChrome: React.FC<{ label: string; barH: number; lines: number[] }> = ({
  label,
  barH,
  lines,
}) => (
  <>
    <div
      style={{
        height: barH,
        backgroundColor: C.slabBar,
        display: 'flex',
        alignItems: 'center',
        paddingLeft: 14,
        gap: 7,
      }}
    >
      <span style={{ width: 7, height: 7, borderRadius: 7, background: C.slabInk, opacity: 0.5 }} />
      <span style={{ width: 7, height: 7, borderRadius: 7, background: C.slabInk, opacity: 0.5 }} />
      <span
        style={{
          fontFamily: F.mono,
          fontSize: 13,
          letterSpacing: 1.6,
          color: C.slabInk,
          marginLeft: 8,
          whiteSpace: 'nowrap',
        }}
      >
        {label}
      </span>
    </div>
    <div style={{ padding: '30px 34px' }}>
      {lines.map((wpc, i) => (
        <div
          key={i}
          style={{
            height: 9,
            width: `${wpc}%`,
            backgroundColor: C.slabInk,
            opacity: 0.13,
            marginBottom: 17,
          }}
        />
      ))}
    </div>
  </>
);

/** A window, pasted onto the spread. Hook-free, so it is safe inside a map. */
const Slab: React.FC<{
  x: number;
  y: number;
  w: number;
  h: number;
  rot: number;
  label: string;
  lines: number[];
  o: number;
  dy: number;
  z: number;
}> = ({ x, y, w, h, rot, label, lines, o, dy, z }) => {
  if (o <= 0.004) return null;
  return (
    <div
      style={{
        position: 'absolute',
        left: x,
        top: y,
        width: w,
        height: h,
        zIndex: z,
        opacity: o,
        overflow: 'hidden',
        transform: `translateY(${dy}px) rotate(${rot}deg)`,
        backgroundColor: C.slab,
        // a hard paste-on shadow: this thing is ON the page, not part of it
        boxShadow: '0 26px 44px rgba(30,20,6,0.34), 0 2px 0 rgba(255,255,255,0.5) inset',
        border: `1px solid ${C.slabBar}`,
      }}
    >
      <SlabChrome label={label} barH={30} lines={lines} />
    </div>
  );
};

/* ------------------------------------ the system monitor, as a window */

const MonitorWindow: React.FC<{ f: number }> = ({ f }) => {
  // act 1 home, then it jumps to the front and to the middle when "pinned"
  const appear = snap(f, 230, 18);
  const pin = snap(f, BEAT.pinned.in - 3, 18);
  const gone = 1 - inOut(f, 416, 22);
  const o = appear * gone;
  if (o <= 0.004) return null;

  const x = mix(1180, 470, pin);
  const y = mix(722, 372, pin);
  const scale = mix(1, 1.16, pin);

  return (
    <div
      style={{
        position: 'absolute',
        left: x,
        top: y,
        zIndex: pin > 0.5 ? 60 : 14,
        opacity: o,
        transform: `translateY(${mix(18, 0, appear) + settle(f, BEAT.pinned.in, 26, 5)}px) scale(${scale})`,
        transformOrigin: 'center center',
        boxShadow: `0 ${mix(20, 40, pin)}px ${mix(36, 66, pin)}px rgba(30,20,6,${mix(0.3, 0.42, pin)})`,
        border: `1px solid ${C.slabBar}`,
        backgroundColor: C.slab,
      }}
    >
      <div
        style={{
          height: 30,
          backgroundColor: C.slabBar,
          display: 'flex',
          alignItems: 'center',
          paddingLeft: 12,
          gap: 7,
        }}
      >
        <span style={{ width: 7, height: 7, borderRadius: 7, background: C.slabInk, opacity: 0.5 }} />
        <span style={{ width: 7, height: 7, borderRadius: 7, background: C.slabInk, opacity: 0.5 }} />
        <span
          style={{
            fontFamily: F.mono,
            fontSize: 13,
            letterSpacing: 1.6,
            color: C.slabInk,
            marginLeft: 8,
          }}
        >
          system monitor
        </span>
      </div>
      {/* a 1:1 crop of the real capture — never upscaled, so it stays sharp */}
      <div style={{ width: 520, height: 152, overflow: 'hidden', position: 'relative' }}>
        <Img
          src={staticFile('shots/band.png')}
          style={{
            position: 'absolute',
            width: GRID.bandW,
            height: GRID.bandH,
            left: -262,
            top: -4,
          }}
        />
      </div>
    </div>
  );
};

/* ------------------------------------------------------- the burying slabs */

const BurySlabs: React.FC<{ f: number }> = ({ f }) => {
  const gone = 1 - inOut(f, 414, 22);
  // Each one lands on a part of the spread that was carrying meaning: the
  // columns, then the monitor, then the headline itself. By the third the
  // page is unreadable — which is the whole complaint, felt rather than said.
  const defs = [
    {
      x: 934, y: 142, w: 892, h: 596, rot: -0.5, label: 'browser',
      lines: [92, 78, 96, 61, 88, 40], at: 272, z: 20,
    },
    {
      x: 1058, y: 466, w: 762, h: 566, rot: 0.9, label: 'mail',
      lines: [70, 94, 52, 86, 74], at: 300, z: 21,
    },
    {
      x: 58, y: 188, w: 946, h: 636, rot: -0.8, label: 'editor',
      lines: [88, 96, 58, 90, 72, 94, 44], at: 328, z: 22,
    },
  ];
  return (
    <>
      {defs.map(({ at, ...d }) => {
        const p = snap(f, at, 13);
        return (
          <Slab
            key={d.label}
            {...d}
            o={p * gone}
            dy={mix(-46, 0, p) + settle(f, at, 22, 4)}
          />
        );
      })}
    </>
  );
};

/* ----------------------------------------------- maximized, and stopping */

/** When each maximization arrives. Everything in the proof beat keys off these. */
const HITS = [712, 736, 758];
// easeOutQuint covers ~97% of the travel in 4 frames, so that is where the
// window actually stops — and where the rule has to answer it.
const ARRIVE = HITS.map((h) => h + 4);
export const proofImpact = (f: number) =>
  Math.max(spike(f, ARRIVE[0]), spike(f, ARRIVE[1]), spike(f, ARRIVE[2]));

const ProofSlabs: React.FC<{ f: number }> = ({ f }) => {
  const gone = 1 - inOut(f, 776, 16);
  const defs = [
    { at: HITS[0], label: 'browser', lines: [92, 74, 96, 58, 86, 66, 94, 48], z: 30 },
    { at: HITS[1], label: 'game', lines: [88, 96, 62, 90, 70, 96, 54, 82], z: 31 },
    { at: HITS[2], label: 'spreadsheet', lines: [96, 58, 92, 76, 88, 60, 94, 70], z: 32 },
  ];
  return (
    <>
      {defs.map((d, i) => {
        const p = snap(f, d.at, 9); // fast in, then dead
        if (p <= 0.004) return null;
        const top = mix(286 - i * 44, 0, p);
        const bottom = GRID.folioRuleY; // it stops here. always.
        // a hair of rebound off the rule, so the stop is felt and not just seen
        const bounce = -5 * spike(f, ARRIVE[i]);
        return (
          <div
            key={d.label}
            style={{
              position: 'absolute',
              left: mix(232 + i * 96, 0, p),
              top,
              width: mix(880, W, p),
              height: bottom - top,
              zIndex: d.z,
              opacity: gone,
              overflow: 'hidden',
              transform: `translateY(${bounce}px)`,
              backgroundColor: C.slab,
              boxShadow: '0 22px 44px rgba(30,20,6,0.36)',
            }}
          >
            <SlabChrome label={`${d.label} — maximized`} barH={34} lines={d.lines} />
          </div>
        );
      })}
    </>
  );
};

/** The annotation that names what just happened, set on the boundary itself. */
const StopNote: React.FC<{ f: number }> = ({ f }) => {
  const a = hold(f, 726, 772, 12);
  if (a <= 0.004) return null;
  // explicit size: children anchored with `right` need a box to be right of
  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: 0,
        width: W,
        height: H,
        zIndex: 70,
        opacity: a,
      }}
    >
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: 822,
          fontFamily: F.mono,
          fontSize: 18,
          letterSpacing: 2,
          color: C.ink,
          borderLeft: `3px solid ${C.red}`,
          paddingLeft: 13,
          whiteSpace: 'nowrap',
        }}
      >
        {T.FIG_3}
      </div>
      <div
        style={{
          position: 'absolute',
          right: GRID.margin,
          top: 846,
          textAlign: 'right',
          fontFamily: F.mono,
          fontSize: 15,
          letterSpacing: 2.6,
          color: C.red,
          whiteSpace: 'nowrap',
        }}
      >
        {T.STOP_NOTE}
      </div>
      {/* a tick dropped onto the rule, where the argument lands */}
      <div
        style={{
          position: 'absolute',
          right: GRID.margin + 6,
          top: 872,
          width: 2,
          height: 24,
          backgroundColor: C.red,
        }}
      />
    </div>
  );
};

/* ---------------------------------------------------------------- figures */

const FigCaption: React.FC<{ f: number }> = ({ f }) => {
  // FIG 1 gives way to FIG 2 in place; FIG 3 lives in StopNote, on the boundary
  const items = [
    { text: T.FIG_1, on: 312, off: 350, x: GRID.margin, y: 838, z: 70, ink: C.ink },
    { text: T.FIG_2, on: 360, off: 408, x: GRID.margin, y: 838, z: 70, ink: C.ink },
  ];
  return (
    <>
      {items.map((it) => {
        const o = hold(f, it.on, it.off, 10);
        if (o <= 0.004) return null;
        return (
          <div
            key={it.text}
            style={{
              position: 'absolute',
              left: it.x,
              top: it.y,
              zIndex: it.z,
              opacity: o,
              fontFamily: F.mono,
              fontSize: 18,
              letterSpacing: 2,
              color: it.ink,
              borderLeft: `3px solid ${C.red}`,
              paddingLeft: 13,
              whiteSpace: 'nowrap',
            }}
          >
            {it.text}
          </div>
        );
      })}
    </>
  );
};

/* ------------------------------------------------------------- pull quote */

const PullQuote: React.FC<{ f: number }> = ({ f }) => {
  const a = ease(f, 466, 20) * (1 - inQ(f, 532, 26));
  if (a <= 0.004) return null;
  const rule = snap(f, 466, 30);
  const lift = mix(26, 0, snap(f, 466, 34)) - 30 * inQ(f, 532, 26);

  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: 0,
        width: W,
        height: H,
        zIndex: 80,
        opacity: a,
      }}
    >
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: 330,
          width: W - GRID.margin * 2,
          height: 2,
          backgroundColor: C.red,
          transform: `scaleX(${rule})`,
          transformOrigin: 'center center',
        }}
      />
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: 372,
          width: W,
          textAlign: 'center',
          transform: `translateY(${lift}px)`,
        }}
      >
        <div
          style={{
            fontFamily: F.display,
            fontSize: 120,
            lineHeight: 1.1,
            color: C.ink,
            letterSpacing: -2,
          }}
        >
          <span style={{ color: C.red }}>“</span>
          {T.QUOTE[0]}
          <br />
          {T.QUOTE[1]}
          <span style={{ color: C.red }}>”</span>
        </div>
        <div
          style={{
            marginTop: 40,
            fontFamily: F.small,
            fontStyle: 'italic',
            fontSize: 27,
            color: C.inkSoft,
            opacity: ease(f, 502, 22),
          }}
        >
          {T.QUOTE_SUB}
        </div>
      </div>
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: 726,
          width: W - GRID.margin * 2,
          height: 2,
          backgroundColor: C.red,
          transform: `scaleX(${rule})`,
          transformOrigin: 'center center',
        }}
      />
    </div>
  );
};

/* ------------------------------------------------------------- the folio */

const Folio: React.FC<{ f: number }> = ({ f }) => {
  // inOut, not snap: easeOutQuint would put the rule across 90% of the spread
  // in three frames, which is a flash, not a line being drawn.
  const draw = inOut(f, 616, 28); // the rule is drawn, left to right
  const plate = snap(f, 640, 26); // the plate is tipped into the strip
  const furn = ease(f, 662, 22);
  const hit = proofImpact(f);
  if (draw <= 0.004) return null;

  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: 0,
        width: W,
        height: H,
        zIndex: 40,
      }}
    >
      {/* The line itself. It thickens upward when a window hits it, so the
          dead stop is felt: the rule is what refuses, not the window. */}
      <div
        style={{
          position: 'absolute',
          left: GRID.margin,
          top: GRID.folioRuleY - 8 * hit,
          width: W - GRID.margin * 2,
          height: 3 + 8 * hit,
          backgroundColor: C.red,
          transform: `scaleX(${draw})`,
          transformOrigin: 'left center',
        }}
      />
      {plate > 0.004 ? (
        <div
          style={{
            position: 'absolute',
            left: GRID.bandX,
            top: GRID.bandY,
            width: GRID.bandW,
            height: GRID.bandH,
            opacity: plate,
            transform: `translateY(${mix(150, 0, plate) + settle(f, 638, 34, 4)}px)`,
            boxShadow: '0 -6px 26px rgba(30,20,6,0.22)',
          }}
        >
          {/* native 1080×160. never scaled, so every readout stays sharp */}
          <Img
            src={staticFile('shots/band.png')}
            style={{ width: GRID.bandW, height: GRID.bandH, display: 'block' }}
          />
        </div>
      ) : null}

      {/* running foot: the furniture that is always on this strip */}
      <div
        style={{
          position: 'absolute',
          left: GRID.bandX + GRID.bandW + 44,
          top: GRID.bandY + 52,
          opacity: furn,
        }}
      >
        <div
          style={{
            fontFamily: F.banner,
            fontSize: 30,
            letterSpacing: 5,
            color: C.ink,
          }}
        >
          {T.FOLIO_RUNNING}
        </div>
        <div
          style={{
            fontFamily: F.mono,
            fontSize: 13,
            letterSpacing: 2.6,
            color: C.inkFaint,
            marginTop: 8,
          }}
        >
          {T.FOLIO_SECTION}
        </div>
      </div>
      <div
        style={{
          position: 'absolute',
          right: GRID.margin,
          top: GRID.bandY + 54,
          fontFamily: F.banner,
          fontSize: 44,
          color: C.ink,
          opacity: furn,
        }}
      >
        {T.FOLIO_NO}
      </div>
    </div>
  );
};

/* ------------------------------------------------------------- sign-off */

const SignOff: React.FC<{ f: number }> = ({ f }) => {
  const a = ease(f, 798, 22);
  if (a <= 0.004) return null;
  return (
    <div
      style={{
        position: 'absolute',
        left: GRID.margin,
        top: GRID.headY,
        width: GRID.L.w,
        opacity: a,
        zIndex: 50,
      }}
    >
      <div
        style={{
          fontFamily: F.banner,
          fontSize: 132,
          lineHeight: 1,
          color: C.ink,
          letterSpacing: -1.6,
          transform: `translateY(${mix(14, 0, snap(f, 798, 26))}px)`,
        }}
      >
        {T.END_WORD}
      </div>
      <div
        style={{
          marginTop: 26,
          fontFamily: F.display,
          fontStyle: 'italic',
          fontSize: 52,
          color: C.red,
          opacity: ease(f, 822, 20),
        }}
      >
        {T.END_LINE}
      </div>
      <div
        style={{
          marginTop: 40,
          width: 96,
          height: 3,
          backgroundColor: C.ink,
          opacity: ease(f, 836, 18),
        }}
      />
      <div
        style={{
          marginTop: 22,
          fontFamily: F.mono,
          fontSize: 26,
          letterSpacing: 0.6,
          color: C.ink,
          opacity: ease(f, 840, 20),
        }}
      >
        {T.END_URL}
      </div>
      <div
        style={{
          marginTop: 26,
          fontFamily: F.mono,
          fontSize: 12.5,
          letterSpacing: 1.7,
          color: C.inkFaint,
          opacity: ease(f, 854, 22),
        }}
      >
        {T.END_CREDITS}
      </div>
    </div>
  );
};

/* ------------------------------------------------------------------ film */

export const Editorial: React.FC = () => {
  const f = useCurrentFrame(); // read once, passed down as a plain prop

  return (
    <AbsoluteFill style={{ backgroundColor: C.paper }}>
      <Paper f={f} />

      {/* the page */}
      <AbsoluteFill>
        <Furniture f={f} />
        <StatementPage f={f} />
        <MechanismPage f={f} />
        <Columns f={f} />
        <SignOff f={f} />
        <Folio f={f} />

        {/* things that sit ON the page */}
        <MonitorWindow f={f} />
        <BurySlabs f={f} />
        <ProofSlabs f={f} />
        <StopNote f={f} />
        <FigCaption f={f} />
        <PullQuote f={f} />
      </AbsoluteFill>

      {/* a last pass of grain over everything, so the slabs are printed too */}
      <AbsoluteFill
        style={{
          backgroundImage: `url(${staticFile('variants/editorial/grain.png')})`,
          backgroundRepeat: 'repeat',
          opacity: 0.34,
          zIndex: 90,
          pointerEvents: 'none',
        }}
      />
      {/* Open on blank paper. Do NOT close on it — the last frame is the
          finished spread, at full strength, so it stands as a poster. The
          music does the fading out instead. */}
      <AbsoluteFill
        style={{
          backgroundColor: C.paper,
          opacity: 1 - ease(f, 0, 14),
          zIndex: 95,
        }}
      />

      {/* ---------------------------------------------------------- sound */}
      <Audio
        src={staticFile('variants/editorial/bed.mp3')}
        volume={(fr) => 0.6 * Math.min(ease(fr, 0, 24), 1 - inQ(fr, 844, 48))}
      />
      {/* The generated bed goes almost perfectly silent from ~15s to ~20s —
          exactly under the pull quote. Silence there is right, but measured at
          a peak of 2/32767 it reads as broken audio rather than as a held
          breath. Room tone keeps the room alive under the quote.
          trimBefore skips a click transient in the file's first second. */}
      <Sequence from={416} durationInFrames={212} layout="none">
        <Audio
          src={staticFile('variants/editorial/room.mp3')}
          trimBefore={40}
          volume={(fr) => 2.8 * Math.min(ease(fr, 0, 26), 1 - inQ(fr, 168, 42))}
        />
      </Sequence>
      {CUES.map((cue, i) => (
        <Sequence key={i} from={cue.at} durationInFrames={60} layout="none">
          <Audio
            src={staticFile(`variants/editorial/${cue.file}`)}
            volume={cue.vol}
          />
        </Sequence>
      ))}
    </AbsoluteFill>
  );
};
