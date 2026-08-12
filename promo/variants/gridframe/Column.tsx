import { C, COL_W, MONO, SCR_W, STRUT_H, WORK_H, ease, hold, softEase } from './layout';
import { CLAIM, REFLOW, cards, logLines } from './schedule';

const PAD = 44;
const MEASURE = COL_W - PAD * 2;

const Readout: React.FC<{ label: string; value: string; lit?: boolean; blink?: number }> = ({
  label,
  value,
  lit,
  blink = 0,
}) => (
  <div style={{ display: 'flex', marginBottom: 13, fontSize: 15, letterSpacing: 0.6 }}>
    <div style={{ width: 118, color: C.faint }}>{label}</div>
    <div style={{ color: lit ? C.blue : C.dim, opacity: blink }}>{value}</div>
  </div>
);

export const Column: React.FC<{ f: number }> = ({ f }) => {
  const reflowed = f >= REFLOW;
  const claimed = f >= CLAIM + 14;

  // the value changes, and blinks once as it does
  const blinkW = f >= REFLOW && f < REFLOW + 3 ? 0.15 : 1;
  const blinkR = f >= CLAIM + 14 && f < CLAIM + 17 ? 0.15 : 1;

  const card = cards.find((c) => f >= c.a - 8 && f < c.b + 8);
  const cardOp = card ? hold(f, card.a, card.b, 9, 9) : 0;
  const subOp = card && card.sub ? hold(f, card.a + 10, card.b, 10, 9) : 0;

  const shown = logLines.filter((l) => f >= l.at);
  const tail = shown.slice(Math.max(0, shown.length - 9));

  return (
    <>
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: 0,
          width: COL_W,
          height: 1080,
          background: C.colBg,
          fontFamily: MONO,
        }}
      >
        {/* the instrument: what the geometry currently is */}
        <div style={{ position: 'absolute', left: PAD, top: 54, width: MEASURE, opacity: ease(f, 16, 14, softEase) }}>
          <Readout label="SCREEN" value={`${SCR_W} × 1080`} blink={1} />
          <Readout
            label="WORK AREA"
            value={reflowed ? `${SCR_W} × ${WORK_H}` : `${SCR_W} × 1080`}
            lit={reflowed}
            blink={blinkW}
          />
          <Readout
            label="RESERVED"
            value={claimed ? `${SCR_W} × ${STRUT_H}  TOP` : '—'}
            lit={claimed}
            blink={blinkR}
          />
        </div>

        <div
          style={{
            position: 'absolute',
            left: PAD,
            top: 172,
            width: MEASURE,
            height: 1,
            background: C.rule,
            opacity: ease(f, 20, 14, softEase),
          }}
        />

        {/* the argument */}
        <div
          style={{
            position: 'absolute',
            left: PAD,
            top: 296,
            width: MEASURE,
            fontSize: 36,
            lineHeight: 1.34,
            letterSpacing: -0.6,
            color: C.text,
            opacity: cardOp,
          }}
        >
          {card ? card.main : ''}
        </div>

        {/* the proof, in small print */}
        <div
          style={{
            position: 'absolute',
            left: PAD,
            top: 492,
            width: MEASURE,
            fontSize: 18,
            lineHeight: 1.55,
            color: C.dim,
            opacity: subOp,
          }}
        >
          {card && card.sub ? card.sub : ''}
        </div>

        <div
          style={{
            position: 'absolute',
            left: PAD,
            top: 812,
            width: MEASURE,
            height: 1,
            background: C.rule,
            opacity: ease(f, 20, 14, softEase),
          }}
        />

        {/* the engine, talking to itself */}
        <div
          style={{
            position: 'absolute',
            left: PAD,
            top: 840,
            width: MEASURE + 20,
            fontSize: 13.5,
            lineHeight: '24px',
            color: C.faint,
            whiteSpace: 'pre',
          }}
        >
          {tail.map((l) => {
            const age = f - l.at;
            const fresh = age < 12;
            return (
              <div
                key={l.at}
                style={{
                  color: fresh ? (l.lit ? C.blue : C.dim) : l.lit ? '#3A5F8E' : C.faint,
                  opacity: age < 3 ? 0.35 + age * 0.22 : 1,
                }}
              >
                {l.tag.padEnd(9, ' ')}
                {l.text}
              </div>
            );
          })}
        </div>
      </div>
    </>
  );
};
