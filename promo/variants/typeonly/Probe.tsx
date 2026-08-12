import React from 'react';
import { AbsoluteFill, useCurrentFrame } from 'remotion';
import { DISPLAY, MONO, PAPER } from './theme';
import { Occluder } from './type';

// Throwaway: does the letterform knockout actually read as occlusion?
export const Probe: React.FC = () => {
  const frame = useCurrentFrame();
  const halo = 8 + (frame % 5) * 8; // 8, 16, 24, 32, 40
  return (
    <AbsoluteFill style={{ backgroundColor: PAPER.bg }}>
      <div
        style={{
          position: 'absolute',
          left: 90,
          top: 430,
          fontFamily: MONO,
          fontSize: 92,
          color: PAPER.ink,
          letterSpacing: '-0.02em',
          whiteSpace: 'pre',
        }}
      >
        CPU 50° 10.0% GPU 51° 7.0%
      </div>
      <div
        style={{
          position: 'absolute',
          left: 140,
          top: 330,
          fontFamily: DISPLAY,
          fontSize: 300,
          color: PAPER.ink,
          letterSpacing: '-0.03em',
          lineHeight: 1,
        }}
      >
        <Occluder knockout={PAPER.bg} halo={halo}>
          BURIES
        </Occluder>
      </div>
      <div
        style={{
          position: 'absolute',
          left: 90,
          top: 80,
          fontFamily: MONO,
          fontSize: 34,
          color: PAPER.soft,
        }}
      >
        halo = {halo}px
      </div>
    </AbsoluteFill>
  );
};
