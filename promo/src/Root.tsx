import React from 'react';
import { AbsoluteFill, Audio, Composition, Sequence, interpolate, staticFile } from 'remotion';
import script from '../script.json';
import { SCENES } from './scenes';
import { C, FPS, H, W } from './theme';

/**
 * Sound effects, by the scene they belong to and the frame within it.
 *
 * These do more work than they used to. With a narrator, effects are decoration; without one
 * they are half the soundtrack, and they are what tells the ear that something happened —
 * the window arriving, the strip appearing, the maximize stopping dead.
 *
 * Each fires a frame or two *before* the movement it belongs to. A sound that starts exactly
 * with the picture reads as late, because the ear is quicker than the eye.
 */
const SFX: Record<string, { file: string; at: number; volume: number }[]> = {
  desks: [{ file: 'audio/tick.mp3', at: 10, volume: 0.3 }],
  buried: [{ file: 'audio/whoosh.mp3', at: 8, volume: 0.55 }],
  ontop: [
    { file: 'audio/whoosh.mp3', at: 0, volume: 0.45 },
    { file: 'audio/thunk.mp3', at: 31, volume: 0.4 },
  ],
  insight: [{ file: 'audio/tick.mp3', at: 2, volume: 0.26 }],
  turn: [{ file: 'audio/reveal.mp3', at: 0, volume: 0.45 }],
  mechanism: [{ file: 'audio/reveal.mp3', at: 2, volume: 0.42 }],
  payoff: [{ file: 'audio/thunk.mp3', at: 21, volume: 0.62 }],
  contents: [{ file: 'audio/tick.mp3', at: 6, volume: 0.26 }],
  cta: [{ file: 'audio/chime.mp3', at: 1, volume: 0.42 }],
};

type Beat = { id: string; scene: string; seconds: number; text: string; sub?: string };

const BEATS = script.beats as Beat[];

const TOTAL = BEATS.reduce((sum, b) => sum + Math.round(b.seconds * FPS), 0);

export const Explainer: React.FC = () => {
  let at = 0;

  const beats = BEATS.map((beat) => {
    const from = at;
    const duration = Math.round(beat.seconds * FPS);
    at += duration;
    return { beat, from, duration };
  });

  return (
    <AbsoluteFill style={{ background: C.bg }}>
      {/* The bed carries the pace now that nobody is talking, so it sits louder than it did
          under a narrator — still under the effects, but present rather than merely felt.
          Faded by hand at both ends, because a generated piece ends when its seconds run out
          and not when the video does. */}
      <Audio
        src={staticFile('audio/music.mp3')}
        volume={(f) =>
          interpolate(f, [0, 20, TOTAL - 40, TOTAL], [0, 0.34, 0.34, 0], {
            extrapolateLeft: 'clamp',
            extrapolateRight: 'clamp',
          })
        }
      />

      {beats.map(({ beat, from, duration }) => {
        const Scene = SCENES[beat.scene];
        if (!Scene) return null;

        return (
          <React.Fragment key={beat.id}>
            <Sequence from={from} durationInFrames={duration} name={beat.id}>
              <Scene text={beat.text} sub={beat.sub} />
            </Sequence>

            {(SFX[beat.scene] ?? []).map((effect, i) => (
              <Sequence key={`${beat.id}-${i}`} from={from + effect.at} name={`sfx:${beat.id}`}>
                <Audio src={staticFile(effect.file)} volume={effect.volume} />
              </Sequence>
            ))}
          </React.Fragment>
        );
      })}
    </AbsoluteFill>
  );
};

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
