import { AbsoluteFill, Audio, Sequence, staticFile, useCurrentFrame } from 'remotion';
import { Column } from './Column';
import { PaneView } from './Panes';
import {
  C,
  COL_W,
  SCR_H,
  SCR_W,
  SCR_X,
  STRUT_H,
  clamp01,
  ease,
  softEase,
} from './layout';
import { chimes, lineHits, panes, slams, snaps, sweeps, ticks } from './schedule';

const sfx = (n: string) => staticFile(`variants/gridframe/${n}.mp3`);

const Cues: React.FC<{ at: number[]; file: string; vol: number; len: number }> = ({
  at,
  file,
  vol,
  len,
}) => (
  <>
    {at.map((t, i) => (
      <Sequence key={`${file}-${i}`} from={t} durationInFrames={len} layout="none">
        <Audio src={sfx(file)} volume={vol} />
      </Sequence>
    ))}
  </>
);

export const GridFrame: React.FC = () => {
  const f = useCurrentFrame();

  // the frame divides itself, before anything else happens
  const divide = ease(f, 4, 13);
  const screenUp = ease(f, 12, 16, softEase);

  // the line that gets drawn under the reserved strip, and never moves again
  const draw = ease(f, 416, 18);
  let flare = 0;
  for (const h of lineHits) {
    if (f >= h && f < h + 10) flare = Math.max(flare, 1 - (f - h) / 10);
  }

  return (
    <AbsoluteFill style={{ backgroundColor: C.black }}>
      {/* ---------------- region one: every word the film says ------------- */}
      <div style={{ opacity: ease(f, 10, 12, softEase) }}>
        <Column f={f} />
      </div>

      {/* ---------------- region two: the screen. No word of the film's gets in. */}
      <div
        style={{
          position: 'absolute',
          left: SCR_X,
          top: 0,
          width: SCR_W,
          height: SCR_H,
          overflow: 'hidden',
        }}
      >
        <div
          style={{
            position: 'absolute',
            inset: 0,
            background: C.scrBg,
            opacity: screenUp,
          }}
        />
        {panes.map((p) => (
          <PaneView key={p.id} p={p} f={f} />
        ))}

        {/* the reserved edge */}
        {draw > 0 ? (
          <div
            style={{
              position: 'absolute',
              left: 0,
              top: STRUT_H - 3,
              width: SCR_W * draw,
              height: 3,
              background: C.blue,
              zIndex: 200,
              boxShadow: flare > 0.02 ? `0 0 ${18 * flare}px rgba(78,155,250,${0.85 * flare})` : 'none',
              opacity: 0.82 + flare * 0.18,
            }}
          />
        ) : null}
        {/* the leading edge of the line as it draws */}
        {draw > 0 && draw < 1 ? (
          <div
            style={{
              position: 'absolute',
              left: SCR_W * draw - 2,
              top: STRUT_H - 13,
              width: 2,
              height: 23,
              background: '#BFD8FF',
              zIndex: 201,
            }}
          />
        ) : null}
      </div>

      {/* the division itself */}
      <div
        style={{
          position: 'absolute',
          left: COL_W - 1,
          top: 0,
          width: 1,
          height: 1080 * divide,
          background: C.ruleLit,
          opacity: 0.9,
        }}
      />

      {/* ---------------- sound -------------------------------------------- */}
      <Audio
        src={sfx('music2')}
        volume={(t) => clamp01(t / 16) * 0.54 * (1 - clamp01((t - 876) / 24) * 0.9)}
      />
      {/* the track resolves and decays under the end card; this holds the room tone */}
      <Sequence from={814} durationInFrames={86} layout="none">
        <Audio src={sfx('outro')} volume={(t) => clamp01(t / 22) * 1.0 * (1 - clamp01((t - 70) / 16))} />
      </Sequence>
      <Cues at={ticks} file="tick" vol={0.32} len={20} />
      <Cues at={snaps} file="snap" vol={0.44} len={26} />
      <Cues at={slams} file="slam" vol={0.7} len={34} />
      <Cues at={sweeps} file="sweep" vol={0.55} len={56} />
      <Cues at={chimes} file="chime" vol={0.58} len={70} />
    </AbsoluteFill>
  );
};
