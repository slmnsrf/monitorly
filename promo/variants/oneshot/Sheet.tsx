import React from 'react';
import { AbsoluteFill } from 'remotion';
import { OneShot } from './OneShot';
import { MONO } from './theme';

// A working tool, not part of the film: sixteen frames of OneShot in one still, so the
// whole 900-frame move can be read at a glance without sixteen browser launches.

export const makeSheet =
  (frames: number[]): React.FC =>
  () => (
    <AbsoluteFill style={{ background: '#222' }}>
      {frames.map((f, i) => (
        <div
          key={f}
          style={{
            position: 'absolute',
            left: (i % 4) * 480,
            top: Math.floor(i / 4) * 270,
            width: 480,
            height: 270,
            overflow: 'hidden',
            outline: '1px solid #444',
          }}
        >
          <div style={{ width: 1920, height: 1080, transform: 'scale(0.25)', transformOrigin: '0 0' }}>
            <OneShot at={f} />
          </div>
          <div
            style={{
              position: 'absolute',
              left: 6,
              top: 4,
              fontFamily: MONO,
              fontSize: 18,
              color: '#E4372E',
            }}
          >
            {f}
          </div>
        </div>
      ))}
    </AbsoluteFill>
  );

export const SheetA = makeSheet([0, 34, 70, 96, 114, 132, 152, 186, 214, 250, 286, 320, 356, 390, 414, 434]);
export const SheetB = makeSheet([452, 470, 490, 506, 524, 540, 552, 562, 569, 571, 580, 596, 612, 630, 646, 660]);
export const SheetC = makeSheet([676, 692, 706, 726, 742, 758, 772, 786, 798, 812, 828, 846, 862, 878, 890, 899]);
