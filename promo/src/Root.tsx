import React from 'react';
import { AbsoluteFill, Audio, Composition, Sequence, interpolate, staticFile } from 'remotion';
import shortCut from '../public/vo/short/manifest.json';
import longCut from '../public/vo/long/manifest.json';
import { SCENES } from './scenes';
import { C, FPS, H, W } from './theme';

/**
 * How long each scene holds after its line finishes.
 *
 * Per beat rather than one flat number, because the pauses are the pacing: a rhetorical turn
 * needs air after it and a list of features does not. Keyed by line id, so re-wording a line
 * moves the cut with it and leaves these alone.
 *
 * The short cut holds barely at all. Fifteen seconds is not a shortened thirty — it is a
 * different film, and the only way to fit an argument into it is to stop pausing.
 */
const HOLD: Record<string, number> = {
  buried: 0.35,
  mechanism: 0.3,
  payoff: 0.5,
  cta: 0.95,

  hook: 0.4,
  ontop: 0.45,
  insight: 0.55,
  contents: 0.5,
};

/**
 * Sound effects, by the scene they belong to and the frame within it.
 *
 * Attached to scenes rather than to lines, so both cuts get them from one table — the scenes
 * are the same components in either, and a whoosh belongs to a window sliding across a screen
 * regardless of which sentence is being read over it.
 */
const SFX: Record<string, { file: string; at: number; volume: number }[]> = {
  // Two frames before the window starts moving: a sound that arrives with the movement reads
  // as late, because the ear is quicker than the eye.
  buried: [{ file: 'audio/whoosh.mp3', at: 38, volume: 0.5 }],
  ontop: [
    { file: 'audio/whoosh.mp3', at: 2, volume: 0.42 },
    { file: 'audio/thunk.mp3', at: 51, volume: 0.34 },
  ],
  mechanism: [{ file: 'audio/reveal.mp3', at: 6, volume: 0.42 }],
  payoff: [{ file: 'audio/thunk.mp3', at: 29, volume: 0.6 }],
  cta: [{ file: 'audio/chime.mp3', at: 2, volume: 0.4 }],
};

type Line = { id: string; scene: string; text: string; file: string; seconds: number };

const framesFor = (line: Line) => Math.round((line.seconds + (HOLD[line.id] ?? 0.5)) * FPS);

const totalFrames = (lines: Line[]) => lines.reduce((sum, l) => sum + framesFor(l), 0);

/**
 * The letters of an initialism are spelled apart in the script so the voice reads them as
 * letters, and put back together here so the caption reads as a word.
 */
const asWritten = (text: string) => text.replace(/\b([A-Z]) (?=[A-Z]\b)/g, '$1');

const Cut: React.FC<{ lines: Line[]; music: string }> = ({ lines, music }) => {
  const total = totalFrames(lines);
  let at = 0;

  const scenes = lines.map((line) => {
    const from = at;
    const duration = framesFor(line);
    at += duration;
    return { line, from, duration };
  });

  return (
    <AbsoluteFill style={{ background: C.bg }}>
      {/* The bed, under everything, at a level that is felt rather than heard. Faded at both
          ends by hand because a generated piece ends when its seconds run out and not when
          the video does. */}
      <Audio
        src={staticFile(music)}
        volume={(f) =>
          interpolate(f, [0, 24, total - 30, total], [0, 0.13, 0.13, 0], {
            extrapolateLeft: 'clamp',
            extrapolateRight: 'clamp',
          })
        }
      />

      {scenes.map(({ line, from, duration }) => {
        const Scene = SCENES[line.scene];
        if (!Scene) return null;

        return (
          <React.Fragment key={line.id}>
            <Sequence from={from} durationInFrames={duration} name={line.id}>
              {/* The narration and the beat it illustrates share one sequence, so a scene
                  cannot drift away from the sentence it belongs to. */}
              <Audio src={staticFile(line.file)} />
              <Scene caption={asWritten(line.text)} />
            </Sequence>

            {(SFX[line.scene] ?? []).map((effect, i) => (
              <Sequence key={`${line.id}-${i}`} from={from + effect.at} name={`sfx:${line.scene}`}>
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
  <>
    <Composition
      id="Short"
      component={Cut}
      defaultProps={{ lines: shortCut.lines as Line[], music: 'audio/music-short.mp3' }}
      durationInFrames={totalFrames(shortCut.lines as Line[])}
      fps={FPS}
      width={W}
      height={H}
    />
    <Composition
      id="Long"
      component={Cut}
      defaultProps={{ lines: longCut.lines as Line[], music: 'audio/music-long.mp3' }}
      durationInFrames={totalFrames(longCut.lines as Line[])}
      fps={FPS}
      width={W}
      height={H}
    />
  </>
);
