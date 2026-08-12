import React from 'react';
import { AbsoluteFill, Img, staticFile } from 'remotion';
import { BANDL, BEZEL, C, SCREEN } from './theme';

/**
 * The monitor. The video frame is not a desk with monitors on it — it is one screen,
 * dead on, filling the frame. The bezel exists for exactly one reason: so that "the
 * screen ends here" is a statement the picture can make.
 */
export const Bezel: React.FC<{
  glow: string;
  glowStrength: number;
  /** At the very end the monitor itself dissolves and the band is still there. */
  plate?: number;
}> = ({ glow, glowStrength, plate = 1 }) => (
  <>
    {/* light spilling off the screen onto the wall behind it */}
    <AbsoluteFill
      style={{
        background: `radial-gradient(1300px 760px at 50% 46%, ${glow} 0%, rgba(0,0,0,0) 72%)`,
        opacity: glowStrength,
      }}
    />
    <div
      style={{
        position: 'absolute',
        left: BEZEL.x,
        top: BEZEL.y,
        width: BEZEL.w,
        height: BEZEL.h,
        borderRadius: BEZEL.r,
        background: `linear-gradient(180deg, ${C.bezel} 0%, #090A0E 100%)`,
        boxShadow:
          'inset 0 1px 0 rgba(255,255,255,0.045), 0 40px 90px rgba(0,0,0,0.65)',
        border: `1px solid ${C.bezelEdge}`,
        opacity: plate,
      }}
    />
  </>
);

/** The power LED on the chin. A small living thing, so the frame is never quite dead. */
export const PowerLed: React.FC<{ frame: number; on: number }> = ({ frame, on }) => {
  const breathe = 0.55 + 0.45 * Math.sin(frame / 22);
  return (
    <div
      style={{
        position: 'absolute',
        left: BEZEL.x + BEZEL.w - 44,
        top: SCREEN.y + SCREEN.h + 16,
        width: 6,
        height: 6,
        borderRadius: 3,
        background: C.blue,
        opacity: on * (0.35 + 0.35 * breathe),
        boxShadow: `0 0 10px ${C.blue}`,
      }}
    />
  );
};

/** Everything inside the glass. Clipped hard — nothing renders past the screen edge. */
export const Screen: React.FC<{ children: React.ReactNode }> = ({ children }) => (
  <div
    style={{
      position: 'absolute',
      left: SCREEN.x,
      top: SCREEN.y,
      width: SCREEN.w,
      height: SCREEN.h,
      overflow: 'hidden',
      borderRadius: 5,
      background: '#000',
    }}
  >
    {children}
  </div>
);

/**
 * The product. Screen-local (0,0,1728,256) on every single frame it is drawn, with no
 * transform of any kind — not a translate, not a scale, not a shake. That constraint is
 * the argument, so it is enforced here rather than trusted to each caller.
 */
export const BandStrip: React.FC<{ opacity?: number }> = ({ opacity = 1 }) => (
  <div
    style={{
      position: 'absolute',
      left: BANDL.x,
      top: BANDL.y,
      width: BANDL.w,
      height: BANDL.h,
      opacity,
    }}
  >
    <Img
      src={staticFile('shots/band.png')}
      style={{ width: '100%', height: '100%', display: 'block' }}
    />
  </div>
);
