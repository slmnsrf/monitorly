import React from 'react';
import { AbsoluteFill, Audio, Composition, Sequence, interpolate, staticFile, useCurrentFrame } from 'remotion';
import script from '../script.json';
import { BandStrip, ease } from './parts';
import { SCENES } from './scenes';
import { C, FPS, H, W } from './theme';

type BeatSpec = { id: string; scene: string; seconds: number; text: string; sub?: string };

const BEATS = script.beats as BeatSpec[];
const TOTAL = BEATS.reduce((sum, b) => sum + Math.round(b.seconds * FPS), 0);

/**
 * Sound effects, by scene and frame within it. With no narrator these are half the
 * soundtrack: the slides are the windows moving, the swaps are the z-order battle, the
 * draw is the line being reserved, and the three slams are the signature — maximized
 * windows hitting the band and stopping dead. Each fires a frame or two before the
 * movement it belongs to, because the ear is quicker than the eye.
 */
const SFX: Record<string, { file: string; at: number; volume: number }[]> = {
  readout: [
    { file: 'audio/tick.mp3', at: 6, volume: 0.38 },
    { file: 'audio/tick.mp3', at: 30, volume: 0.3 },
    { file: 'audio/tick.mp3', at: 54, volume: 0.3 },
  ],
  buried: [
    { file: 'audio/slide.mp3', at: 6, volume: 0.42 },
    { file: 'audio/slide.mp3', at: 34, volume: 0.38 },
  ],
  pinned: [
    { file: 'audio/slide.mp3', at: 2, volume: 0.3 },
    { file: 'audio/swap.mp3', at: 36, volume: 0.55 },
    { file: 'audio/swap.mp3', at: 48, volume: 0.55 },
  ],
  thesis: [
    { file: 'audio/slide.mp3', at: 8, volume: 0.28 },
    { file: 'audio/tick.mp3', at: 46, volume: 0.3 },
  ],
  turn: [{ file: 'audio/draw.mp3', at: 32, volume: 0.22 }],
  reserve: [
    { file: 'audio/draw.mp3', at: 0, volume: 0.42 },
    { file: 'audio/slide.mp3', at: 28, volume: 0.36 },
    { file: 'audio/tick.mp3', at: 68, volume: 0.3 },
  ],
  slams: [
    { file: 'audio/slam.mp3', at: 18, volume: 0.75 },
    { file: 'audio/slam.mp3', at: 48, volume: 0.85 },
    { file: 'audio/slam.mp3', at: 78, volume: 0.95 },
  ],
  endshere: [
    { file: 'audio/tick.mp3', at: 6, volume: 0.3 },
    { file: 'audio/slam.mp3', at: 36, volume: 0.4 },
    { file: 'audio/tick.mp3', at: 50, volume: 0.26 },
  ],
  glance: [
    { file: 'audio/slide.mp3', at: 0, volume: 0.3 },
    ...[12, 19, 26, 33, 40, 47].map((at) => ({ file: 'audio/tick.mp3', at, volume: 0.26 })),
  ],
  cta: [
    { file: 'audio/chime.mp3', at: 4, volume: 0.55 },
    { file: 'audio/tick.mp3', at: 40, volume: 0.26 },
  ],
};

// Global frames at which the reserved strip changes state. Derived from the beat table:
// the strip belongs to the whole film from the turn onward, not to any one scene.
const starts: Record<string, number> = {};
{
  let at = 0;
  for (const b of BEATS) {
    starts[b.id] = at;
    at += Math.round(b.seconds * FPS);
  }
}

const LINE_DRAWS = starts.reserve; // the line draws as the reserve beat opens
const BAND_RISES = starts.reserve + 32; // the band slides up once the line is across
const IMPACTS: Array<{ at: number; strength: number }> = [
  { at: starts.slams + 22, strength: 1 }, // game
  { at: starts.slams + 52, strength: 1 }, // spreadsheet
  { at: starts.slams + 82, strength: 1 }, // code
  { at: starts.endshere + 40, strength: 0.55 }, // "HERE." landing
];

/**
 * The strip, rendered OUTSIDE the beat sequences and after them, so nothing any scene
 * draws can ever paint over it. Reserved means reserved; the composition obeys the
 * product's rule the same way the OS does.
 */
const ReservedStrip: React.FC = () => {
  const frame = useCurrentFrame();
  if (frame < LINE_DRAWS) return null;

  const pulse = IMPACTS.reduce((max, i) => {
    const p = frame >= i.at ? Math.max(0, 1 - (frame - i.at) / 12) * i.strength : 0;
    return Math.max(max, p);
  }, 0);

  return (
    <BandStrip
      line={ease(frame, LINE_DRAWS, 26)}
      rise={ease(frame, BAND_RISES, 26)}
      pulse={pulse}
    />
  );
};

export const Explainer: React.FC = () => (
  <AbsoluteFill style={{ background: C.bg }}>
    {/* The bed carries the pace now that nobody is talking. Faded by hand at both ends,
        because a generated piece ends when its seconds run out, not when the film does. */}
    <Audio
      src={staticFile('audio/music.mp3')}
      volume={(f) =>
        interpolate(f, [0, 20, TOTAL - 50, TOTAL], [0, 0.34, 0.34, 0], {
          extrapolateLeft: 'clamp',
          extrapolateRight: 'clamp',
        })
      }
    />

    {BEATS.map((beat) => {
      const Scene = SCENES[beat.scene];
      if (!Scene) return null;

      return (
        <React.Fragment key={beat.id}>
          <Sequence
            from={starts[beat.id]}
            durationInFrames={Math.round(beat.seconds * FPS)}
            name={beat.id}
          >
            <Scene text={beat.text} sub={beat.sub} />
          </Sequence>

          {(SFX[beat.scene] ?? []).map((effect, i) => (
            <Sequence
              key={`${beat.id}-sfx-${i}`}
              from={starts[beat.id] + effect.at}
              name={`sfx:${beat.id}`}
            >
              <Audio src={staticFile(effect.file)} volume={effect.volume} />
            </Sequence>
          ))}
        </React.Fragment>
      );
    })}

    <ReservedStrip />
  </AbsoluteFill>
);

export const RemotionRoot: React.FC = () => (
  <Composition
    id="Explainer"
    component={Explainer}
    durationInFrames={TOTAL}
    fps={FPS}
    width={W}
    height={H}
  />
);
