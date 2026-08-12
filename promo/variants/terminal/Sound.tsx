import React from 'react';
import { Audio, Sequence, staticFile } from 'remotion';

const f = (n: string) => staticFile(`variants/terminal/${n}.mp3`);

export type Cue = { at: number; name: string; vol: number; cut?: number };

/**
 * Every impact cue is derived from the same landings() the picture uses, so a
 * clack can never drift off the frame where the window actually stops.
 */
export const Sound: React.FC<{ cues: Cue[]; end: number }> = ({ cues, end }) => (
  <>
    <Sequence from={0}>
      <Audio
        src={f('music')}
        volume={(fr) =>
          Math.min(1, fr / 24) * (fr > end - 48 ? Math.max(0, (end - fr) / 48) : 1) * 0.4
        }
      />
    </Sequence>
    {/* `cut` trims a one-shot's ring so that rapid hits stay dry instead of smearing
        into each other — the pile-on is a drum fill, not a wash. */}
    {cues.map((c, i) => (
      <Sequence key={i} from={Math.round(c.at)} durationInFrames={c.cut ?? undefined}>
        <Audio src={f(c.name)} volume={c.vol} />
      </Sequence>
    ))}
  </>
);
