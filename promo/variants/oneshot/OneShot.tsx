import React from 'react';
import { AbsoluteFill, useCurrentFrame } from 'remotion';
import { cam, camTransform, shake } from './camera';
import { C, DOCK } from './theme';
import { World } from './World';
import { Band, Maximized } from './Screen';
import { Sound } from './Sound';

// Thirty seconds, one move, no cuts. The camera falls down a column of type, is stopped
// dead by a line at nineteen seconds, and never gets below it again.

export const OneShot: React.FC<{ at?: number }> = ({ at }) => {
  const live = useCurrentFrame();
  const frame = at ?? live;
  const c = cam(frame);
  const jolt = shake(frame);
  const docked = frame >= DOCK;

  return (
    <AbsoluteFill style={{ backgroundColor: C.ground, overflow: 'hidden' }}>
      {at === undefined ? <Sound /> : null}
      <AbsoluteFill style={{ transform: `translateY(${jolt}px)` }}>
        {/* the world: one continuous column, 11,000px tall, never cut */}
        <div
          style={{
            position: 'absolute',
            left: 0,
            top: 0,
            width: 0,
            height: 0,
            transform: camTransform(c),
            transformOrigin: '0 0',
          }}
        >
          <World frame={frame} />
        </div>

        {docked ? <Maximized frame={frame} /> : null}

        {/* a light on the grey, so the concrete is lit rather than printed. Fixed to the
            frame, never to the world — it is the room, not a thing in it. It stops at
            the line: the band is a real capture and nothing is allowed on top of it. */}
        <div
          style={{
            position: 'absolute',
            left: 0,
            top: 0,
            width: '100%',
            height: '100%',
            background:
              'linear-gradient(179deg, rgba(255,255,255,0.11) 0%, rgba(255,255,255,0.02) 40%, rgba(14,17,22,0.05) 80%, rgba(14,17,22,0.11) 100%)',
          }}
        />

        {docked ? <Band frame={frame} /> : null}
      </AbsoluteFill>
    </AbsoluteFill>
  );
};
