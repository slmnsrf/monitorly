import React from 'react';
import { Audio, Sequence, staticFile } from 'remotion';
import { DOCK } from './theme';

// No voiceover. The bed is one unbroken take, like the picture, and every effect is
// physics: three panels sliding over the readout, a fall, the stop, the strip powering
// up, three windows finding the same floor. Cues fire two frames early because the ear
// is quicker than the eye.
//
// The bed runs out of music at about 27.5s, so a still pad and two bell tones carry the
// settle. The film must not end in digital silence — it ends in quiet, which is a
// different thing.

const src = (f: string) => staticFile(`variants/oneshot/${f}`);

const sfx = (file: string, at: number, vol: number, trim = 0, len = 140) => (
  <Sequence key={`${file}${at}`} from={at} durationInFrames={len} layout="none">
    <Audio src={src(file)} volume={vol} trimBefore={trim} />
  </Sequence>
);

export const Sound: React.FC = () => (
  <>
    <Audio
      src={src('bed.mp3')}
      volume={(f) =>
        Math.min(1, f / 20) *
        // the stop takes the music down with it for a second, then it comes back warm
        (f >= DOCK - 2 && f < DOCK + 30 ? 0.3 : 0.56)
      }
    />

    {/* 3.3s — the windows arrive */}
    {sfx('slide.mp3', 98, 0.32)}
    {sfx('slide.mp3', 110, 0.32)}
    {sfx('slide.mp3', 122, 0.38)}

    {/* 16.7s — the fall. This one builds to its peak at the end of the file, which is
        why it starts where it starts: the peak lands on the frame of the impact. */}
    {sfx('fall.mp3', 501, 0.5, 3, 80)}

    {/* 19.0s — the stop. Two layers: weight, and the edge on top of it. */}
    {sfx('slam.mp3', DOCK - 2, 0.78, 0, 80)}
    {sfx('impact.mp3', DOCK - 2, 0.3, 0, 70)}
    {sfx('latch.mp3', DOCK + 20, 0.5)}

    {/* 21.9s, 23.6s, 25.3s — three windows, one floor */}
    {sfx('thunk.mp3', 656, 0.62, 0, 40)}
    {sfx('thunk.mp3', 706, 0.62, 0, 40)}
    {sfx('thunk.mp3', 756, 0.75, 0, 40)}
    {/* nothing on the lift at 786. Every sample here is something landing, and cueing a
        departure with an arrival is worse than cueing it with the pad already running. */}

    {/* the settle */}
    <Sequence from={738} durationInFrames={168} layout="none">
      <Audio
        src={src('tail.mp3')}
        trimBefore={5}
        volume={(f) => Math.min(1, f / 34) * Math.min(1, Math.max(0, 168 - f) / 26) * 0.5}
      />
    </Sequence>
    <Sequence from={820} durationInFrames={82} layout="none">
      <Audio src={src('chime.mp3')} volume={(f) => Math.min(1, Math.max(0, 82 - f) / 18) * 0.5} />
    </Sequence>
  </>
);
