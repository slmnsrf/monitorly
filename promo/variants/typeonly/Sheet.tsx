import React from 'react';
import { AbsoluteFill, Sequence } from 'remotion';
import { Film } from './Film';
import { MONO } from './theme';

// A contact sheet: the same film sampled at twelve moments, so one still render
// shows the whole cut. Throwaway scaffolding, never part of the video.
const AT = [552, 562, 570, 580, 588, 596, 606, 614, 624, 690, 736, 860];

export const Sheet: React.FC = () => {
  const cw = 1920 / 4;
  const ch = 1080 / 4;
  return (
    <AbsoluteFill style={{ backgroundColor: '#333' }}>
      {AT.map((t, i) => (
        <div
          key={t}
          style={{
            position: 'absolute',
            left: (i % 4) * cw,
            top: Math.floor(i / 4) * ch,
            width: cw,
            height: ch,
            overflow: 'hidden',
            outline: '1px solid #555',
          }}
        >
          <div style={{ width: 1920, height: 1080, transform: 'scale(0.25)', transformOrigin: 'left top' }}>
            <Sequence from={-t} durationInFrames={100000} layout="none">
              <Film />
            </Sequence>
          </div>
          <div
            style={{
              position: 'absolute',
              left: 6,
              top: 4,
              fontFamily: MONO,
              fontSize: 15,
              color: '#0f0',
              background: '#000a',
              padding: '1px 5px',
            }}
          >
            {t}
          </div>
        </div>
      ))}
    </AbsoluteFill>
  );
};
