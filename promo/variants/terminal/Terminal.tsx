import React from 'react';
import { AbsoluteFill, Img, staticFile, useCurrentFrame } from 'remotion';
import { C, CH, COLS, CW, MONO, ROWS, ease, lin, pulse, snap, x, y } from './grid';
import { T, Block, Caret } from './Type';
import { Cue, Sound } from './Sound';
import {
  CHROME_ROWS,
  FLOOD,
  PILE,
  RESERVE_TOP,
  SCREEN_BOTTOM,
  WinState,
  docLine,
  floodAt,
  isCovered,
  landings,
  netBars,
  readout,
  visibleChars,
} from './model';

// The beat sheet. 900 frames at 30fps.
const B = {
  there: 0,
  bury: 64,
  ontop: 180,
  turn: 285,
  reserve: 410,
  pile: 560,
  facts: 670,
  mark: 780,
  end: 900,
};

const FLOOD2 = B.reserve + 58; // the second flood: identical, one parameter changed

// Every frame at which a window hits the reserved boundary and fails to pass it.
export const IMPACTS = [
  ...landings(FLOOD, FLOOD2, RESERVE_TOP),
  ...landings(PILE, B.pile, RESERVE_TOP),
];
// ...and the frames at which windows land on the floor in the burial, where there is
// nothing to stop them.
export const BURIALS = landings(FLOOD, B.bury, SCREEN_BOTTOM);

const hitRule = (frame: number) => {
  let v = 0;
  for (const t of IMPACTS) v = Math.max(v, pulse(frame, t - 1, 1, 9));
  return v;
};


// ---------------------------------------------------------------------------

const windowsAt = (frame: number): WinState[] => {
  if (frame < B.turn + 20) {
    const retract = 1 - snap(frame, B.turn, 18);
    if (retract <= 0.001) return [];
    return floodAt(FLOOD, frame, B.bury, SCREEN_BOTTOM, retract);
  }
  if (frame < B.facts) {
    const retract = 1 - snap(frame, B.facts - 16, 16);
    if (retract <= 0.001) return [];
    return [
      ...floodAt(FLOOD, frame, FLOOD2, RESERVE_TOP, retract),
      ...floodAt(PILE, frame, B.pile, RESERVE_TOP, retract),
    ];
  }
  return [];
};

// The running log. One line, hard cuts, no animation — a machine writing to stderr.
type Log = { at: number; text: string; tone?: 'warm' | 'rule' | 'text' };
const LOG: Log[] = [
  { at: 8, text: 'readout on display 2 · bottom edge · 160 px' },
  { at: B.bury, text: 'OPEN chrome' },
  { at: B.bury + 27, text: 'OPEN code' },
  { at: B.bury + 54, text: 'OPEN slack' },
  { at: B.bury + 92, text: 'readout occluded', tone: 'warm' },
  { at: B.ontop, text: 'ALWAYS ON TOP = 1', tone: 'text' },
  { at: B.ontop + 34, text: 'readout now covers 4 rows of every window', tone: 'warm' },
  { at: B.turn, text: '' },
  { at: B.reserve + 6, text: 'SHAppBarMessage(ABM_NEW, ABE_BOTTOM)', tone: 'rule' },
  { at: B.reserve + 30, text: 'work area  1920 × 1080  ->  1920 × 920', tone: 'rule' },
  { at: FLOOD2 - 4, text: 'OPEN chrome, code, slack' },
  { at: FLOOD2 + 70, text: 'no window can address those rows' },
  { at: B.pile, text: 'MAXIMISE' },
  { at: B.pile + 40, text: 'OPEN everything else' },
  { at: B.pile + 90, text: 'readout unchanged' },
  { at: B.facts, text: '' },
  { at: B.mark + 70, text: 'end of report' },
];

const logAt = (frame: number) => {
  let cur: Log = { at: 0, text: '' };
  for (const l of LOG) if (frame >= l.at) cur = l;
  return cur;
};

const FACTS: [string, string][] = [
  ['FOCUS', 'NEVER TAKEN'],
  ['ALT+TAB', 'ABSENT'],
  ['TASKBAR', 'ABSENT'],
  ['ADMIN', 'NOT REQUIRED'],
  ['LICENCE', 'MIT'],
];
const FACT_FRAMES = FACTS.map((_, i) => B.facts + 14 + i * 7);

const CUES: Cue[] = [
  { at: 4, name: 'boot', vol: 0.4 },
  // the burial: three sweeps, then the sound of it being over
  ...FLOOD.map((d, i) => ({ at: B.bury + d.at, name: 'flood', vol: 0.34 + i * 0.06 })),
  { at: BURIALS[2] + 2, name: 'clack', vol: 0.42 },
  { at: B.ontop, name: 'clack', vol: 0.3 },
  // the turn
  // lands on the full stop, not on the first character of the reveal
  { at: B.turn + 59, name: 'sub', vol: 0.6 },
  // the reservation
  { at: B.reserve + 6, name: 'tick', vol: 0.5 },
  { at: B.reserve + 18, name: 'draw', vol: 0.55 },
  // the identical flood — the same three sweeps, now with something to hit
  ...FLOOD.map((d, i) => ({ at: FLOOD2 + d.at, name: 'flood', vol: 0.34 + i * 0.06 })),
  ...landings(FLOOD, FLOOD2, RESERVE_TOP).map((t) => ({ at: t, name: 'stop', vol: 0.5 })),
  // the pile-on: five hard stops in two seconds
  { at: B.pile, name: 'flood', vol: 0.42 },
  ...landings(PILE, B.pile, RESERVE_TOP).map((t, i) => ({
    at: t,
    name: 'stop',
    vol: 0.46 + i * 0.035,
    cut: 11,
  })),
  // the facts
  ...FACT_FRAMES.map((t) => ({ at: t, name: 'tick', vol: 0.42 })),
  { at: B.mark + 8, name: 'draw', vol: 0.35 },
];

const clock = (frame: number) => {
  const s = 41 * 60 + 2 + Math.floor(frame / 30);
  const hh = 9;
  const mm = Math.floor(s / 60) % 60;
  const ss = s % 60;
  return `${hh}:${String(mm).padStart(2, '0')}:${String(ss).padStart(2, '0')}`;
};

// ---------------------------------------------------------------------------

const Windows: React.FC<{ wins: WinState[]; frame: number }> = ({ wins, frame }) => (
  <>
    {wins.map((w, wi) => {
      const maxN = w.rows.reduce((m, r) => Math.max(m, r.n), 0);
      // content is clipped to the NARROWEST arrived row, so no text ever appears
      // outside the wipe edge that is still travelling
      const minN = w.rows.length ? w.rows.reduce((m, r) => Math.min(m, r.n), 1e9) : 0;
      if (maxN === 0) return null;
      const top = w.rows[0];
      const lines: string[] = [];
      for (let i = 1; i < w.rows.length; i++) lines.push(docLine(wi * 97 + i, w.def.w - 4));
      return (
        <div key={wi} style={{ position: 'absolute', inset: 0 }}>
          {w.rows.map((r) => (
            <div
              key={r.r}
              style={{
                position: 'absolute',
                left: x(w.def.col),
                top: y(r.r),
                width: CW * r.n,
                height: CH,
                background: r.r === w.def.row ? C.winEdge : C.win[w.def.tint % C.win.length],
              }}
            />
          ))}
          {/* what the window is full of. Dim, but real words, so losing rows of it reads. */}
          <div
            style={{
              position: 'absolute',
              left: x(w.def.col) + CW * 2,
              top: y(w.def.row + 1),
              width: CW * Math.max(0, minN - 4),
              height: CH * Math.max(0, w.rows.length - 1),
              overflow: 'hidden',
              fontFamily: MONO,
              fontSize: 40,
              lineHeight: `${CH}px`,
              fontWeight: 300,
              color: C.winText,
              whiteSpace: 'pre',
            }}
          >
            {lines.join('\n')}
          </div>
          {top && top.n > w.def.label.length + 4 ? (
            <T col={w.def.col + 2} row={w.def.row} s={1} color="#5d6875" weight={400}>
              {w.def.label}
            </T>
          ) : null}
        </div>
      );
    })}
  </>
);

const Band: React.FC<{
  frame: number;
  reserved: number;
  z: number;
  hit: number;
  onTop: boolean;
}> = ({ frame, reserved, z, hit, onTop }) => {
  const pieces = readout(frame);
  const tone = (t: string) =>
    t === 'label' ? C.dim : t === 'sub' ? C.mid : t === 'warm' ? C.warm : C.text;
  return (
    <div style={{ position: 'absolute', inset: 0, zIndex: z }}>
      {/* The strip is opaque — it is a surface, not a transparency. That is the whole
          reason it reads as being ON something when it is put on top. */}
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: y(RESERVE_TOP),
          width: 1920,
          height: CH * 4,
          background: C.bg,
          boxShadow: onTop ? '0 -18px 40px rgba(0,0,0,0.85)' : 'none',
        }}
      />
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: y(RESERVE_TOP),
          width: 1920,
          height: CH * 4,
          background: `linear-gradient(180deg, rgba(77,157,255,${0.09 * reserved}), rgba(77,157,255,0))`,
        }}
      />
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: y(RESERVE_TOP) - (reserved > 0 ? hit * 2 : 0),
          height: 2 + (reserved > 0 ? hit * 4 : 0),
          width: 1920 * Math.max(0.0001, reserved > 0 ? reserved : 1),
          background: reserved > 0 ? (hit > 0.05 ? '#cfe4ff' : C.rule) : C.faint,
          boxShadow:
            reserved > 0 ? `0 0 ${18 * reserved + 40 * hit}px rgba(77,157,255,${0.5 + 0.5 * hit})` : 'none',
        }}
      />
      {/* the band assembles cell by cell, left to right, the way it does on launch */}
      {pieces.map((p, i) => (
        <T
          key={i}
          col={p.col}
          row={p.row}
          s={p.s}
          color={tone(p.tone)}
          weight={p.tone === 'label' ? 400 : 300}
          opacity={ease(frame, 4 + p.col * 0.28, 7)}
        >
          {p.text}
        </T>
      ))}
      <T
        col={68}
        row={24}
        s={2}
        color={reserved > 0.5 ? C.rule : C.dim}
        weight={300}
        opacity={ease(frame, 4 + 68 * 0.28, 7)}
      >
        {netBars(frame, 5)}
      </T>
    </div>
  );
};

// ---------------------------------------------------------------------------

export const Terminal: React.FC = () => {
  const frame = useCurrentFrame();
  const wins = windowsAt(frame);
  const bandOnTop = frame >= B.ontop && frame < B.turn;
  const reserved = ease(frame, B.reserve + 18, 12);

  const vc = visibleChars(bandOnTop ? [] : wins);
  const hit = hitRule(frame);
  const log = logAt(frame);
  const logColor =
    log.tone === 'warm' ? C.warm : log.tone === 'rule' ? C.rule : log.tone === 'text' ? C.text : C.mid;

  // how much of every window the always-on-top strip is sitting on
  let covering = 0;
  if (bandOnTop) {
    for (let r = RESERVE_TOP; r < SCREEN_BOTTOM; r++)
      for (let c = 0; c < COLS; c++) if (isCovered(c, r, wins)) covering++;
  }

  // the major grid — the 4×4 cell block that an XL character occupies
  const guides: React.ReactNode[] = [];
  for (let c = 4; c < COLS; c += 4)
    guides.push(
      <div key={'g' + c} style={{ position: 'absolute', left: x(c), top: 0, width: 1, height: 1080, background: '#0e131a' }} />
    );

  return (
    <AbsoluteFill style={{ background: C.bg, fontFamily: MONO, overflow: 'hidden' }}>
      <Sound cues={CUES} end={B.end} />
      {guides}

      {/* ---- header. Above everything: it is the film's narrator, not part of the
           desktop, so no window is ever allowed to cover it. ---- */}
      <div style={{ position: 'absolute', inset: 0, zIndex: 9, opacity: 1 - ease(frame, B.end - 38, 16) }}>
      <T col={2} row={0} s={1} color={C.mid} weight={400} opacity={ease(frame, 0, 12)}>
        MONITORLY
      </T>
      <T col={13} row={0} s={1} color={C.dim} opacity={ease(frame, 3, 12)}>
        {`DISPLAY 2   ${clock(frame)}`}
      </T>
      <T col={78} row={0} s={1} color={C.dim} right opacity={ease(frame, 6, 12)}>
        READOUT VISIBLE
      </T>
      <T
        col={78}
        row={1}
        s={1}
        right
        weight={400}
        color={vc.seen < vc.total ? C.warm : reserved > 0.5 ? C.rule : C.text}
        opacity={ease(frame, 6, 12)}
      >
        {`${vc.seen}/${vc.total}`}
      </T>
      {frame > FLOOD2 + 6 && frame < B.facts ? (
        <T col={78} row={2} s={1} right color={C.dim} opacity={ease(frame, FLOOD2 + 6, 10)}>
          {`WAS 0/${vc.total}`}
        </T>
      ) : null}
      {bandOnTop && covering > 0 ? (
        <T col={78} row={2} s={1} right color={C.warm} opacity={ease(frame, B.ontop + 30, 10)}>
          {`COVERING ${covering} CELLS`}
        </T>
      ) : null}

      {/* ---- the log ---- */}
      <T col={2} row={1} s={1} color={logColor} weight={log.tone ? 400 : 300}>
        {log.text}
      </T>
      <Caret col={2 + log.text.length} row={1} frame={frame} color={C.dim} />
      </div>

      {/* ---- the band, under the windows until always-on-top puts it over them ---- */}
      {!bandOnTop ? (
        <Band frame={frame} reserved={reserved} z={1} hit={hit} onTop={false} />
      ) : null}
      <div style={{ position: 'absolute', inset: 0, zIndex: 2 }}>
        <Windows wins={wins} frame={frame} />
      </div>
      {bandOnTop ? <Band frame={frame} reserved={reserved} z={3} hit={hit} onTop /> : null}

      {/* ---- the work area itself shrinking: the only thing SHAppBarMessage does ---- */}
      {frame > B.reserve + 12 && frame < FLOOD2 + 12 ? (
        <div
          style={{
            position: 'absolute',
            left: 0,
            top: y(CHROME_ROWS),
            width: 1920 - 2,
            height: y(SCREEN_BOTTOM - 4 * reserved) - y(CHROME_ROWS) - 2,
            border: '1px solid rgba(77,157,255,0.45)',
            zIndex: 5,
            opacity: ease(frame, B.reserve + 12, 8) * (1 - ease(frame, FLOOD2 - 2, 10)),
          }}
        />
      ) : null}

      {/* ---- beat 4: the turn ---- */}
      <div style={{ position: 'absolute', inset: 0, zIndex: 4, opacity: 1 - ease(frame, B.reserve - 2, 10) }}>
        <T col={2} row={8} s={4} weight={200} reveal={(frame - (B.turn + 12)) * 1.6}>
          WINDOWS OVERLAP.
        </T>
        <T col={2} row={13} s={4} weight={300} reveal={(frame - (B.turn + 48)) * 1.6}>
          SO THIS IS NOT ONE.
        </T>
      </div>

      {/* ---- beat 5: the reservation, drawn on the ruler ---- */}
      {/* stated while the field is empty, gone before the flood reaches these rows */}
      {frame > B.reserve + 16 && frame < FLOOD2 + 12 ? (
        <div
          style={{
            position: 'absolute',
            inset: 0,
            zIndex: 5,
            opacity: reserved * (1 - ease(frame, FLOOD2 - 2, 10)),
          }}
        >
          <T col={2} row={21} s={1} color={C.rule} weight={400}>
            {'RESERVED   4 ROWS   160 PX   ABE_BOTTOM'}
          </T>
          <T col={78} row={21} s={1} right color={C.rule} opacity={0.65}>
            {'WORK AREA  1920 × 920'}
          </T>
        </div>
      ) : null}

      {/* ---- beat 7: the facts ---- */}
      {frame >= B.facts && frame < B.mark + 12 ? (
        <div style={{ position: 'absolute', inset: 0, zIndex: 6, opacity: 1 - ease(frame, B.mark, 10) }}>
          {FACTS.map(([k, v], i) => {
            const on = ease(frame, FACT_FRAMES[i], 5);
            return (
              <React.Fragment key={k}>
                <T col={2} row={6 + i * 3} s={2} color={C.mid} weight={300} opacity={on}>
                  {k}
                </T>
                <T col={78} row={6 + i * 3} s={2} right color={C.text} weight={300} opacity={on}>
                  {v}
                </T>
              </React.Fragment>
            );
          })}
        </div>
      ) : null}

      {/* ---- beat 8: the mark, and the evidence at 1:1 ---- */}
      {frame >= B.mark ? (
        <div style={{ position: 'absolute', inset: 0, zIndex: 7 }}>
          {/* everything but the readout leaves the screen at the end, which is
              precisely what the app does */}
          <div style={{ opacity: 1 - ease(frame, B.end - 38, 16) }}>
            <T col={2} row={7} s={4} weight={300} reveal={(frame - (B.mark + 8)) * 1.4}>
              MONITORLY
            </T>
            <T col={2} row={14} s={1} color={C.dim} opacity={ease(frame, B.mark + 36, 12)}>
              {'ACTUAL CAPTURE   1080 × 160   1:1'}
            </T>
            <div style={{ opacity: ease(frame, B.mark + 40, 14) }}>
              <Img
                src={staticFile('shots/band.png')}
                style={{
                  position: 'absolute',
                  left: x(2),
                  top: y(15),
                  width: CW * 45,
                  height: CH * 4,
                }}
              />
            </div>
          </div>
          <T col={2} row={21} s={1} color={C.mid} opacity={ease(frame, B.mark + 24, 12)}>
            github.com/slmnsrf/monitorly
          </T>
        </div>
      ) : null}
    </AbsoluteFill>
  );
};
