import React from 'react';

// ---------------------------------------------------------------------------
// The one mechanic the whole film rests on.
//
// A window covers what is behind it because it is opaque. Type is not opaque —
// you read through the counter of an O. So every word that acts as a window in
// this film is drawn twice: once as a solid silhouette in the *background*
// colour, fattened by a stroke so it carries a margin of its own emptiness,
// and once on top in ink. The result is a plane the exact shape of a letter,
// and anything behind it is eaten in that shape.
//
// No rectangles. The words do the covering themselves.
// ---------------------------------------------------------------------------

export const Occluder: React.FC<{
  children: React.ReactNode;
  knockout: string; // the colour of the world behind — the "paper" of this layer
  halo?: number; // how much emptiness the word carries around itself, px
  style?: React.CSSProperties;
}> = ({ children, knockout, halo = 18, style }) => {
  return (
    <span style={{ position: 'relative', display: 'inline-block', ...style }}>
      {/* the plane: a solid silhouette of the word, grown by the halo */}
      <span
        aria-hidden
        style={{
          position: 'absolute',
          left: 0,
          top: 0,
          color: knockout,
          WebkitTextStrokeWidth: halo,
          WebkitTextStrokeColor: knockout,
          whiteSpace: 'pre',
        }}
      >
        {children}
      </span>
      {/* the word */}
      <span style={{ position: 'relative', whiteSpace: 'pre' }}>{children}</span>
    </span>
  );
};

// ---------------------------------------------------------------------------
// Timing helpers. Pure functions of the frame — never a hook, so the hook count
// can never change between frames.
// ---------------------------------------------------------------------------

export const clamp01 = (v: number) => (v < 0 ? 0 : v > 1 ? 1 : v);

export const ease = (frame: number, delay: number, over: number) =>
  clamp01((frame - delay) / Math.max(1, over));

// cubic out — everything in this film arrives and stops
export const outCubic = (t: number) => 1 - Math.pow(1 - t, 3);
export const outQuint = (t: number) => 1 - Math.pow(1 - t, 5);
export const inQuad = (t: number) => t * t;
export const inCubic = (t: number) => t * t * t;

export const arrive = (frame: number, delay: number, over: number) =>
  outCubic(ease(frame, delay, over));

export const slam = (frame: number, delay: number, over: number) =>
  inCubic(ease(frame, delay, over));

// deterministic wobble for live-looking digits
export const noise = (t: number, seed: number) =>
  Math.sin(t * 0.11 + seed) * 0.5 + Math.sin(t * 0.037 + seed * 2.3) * 0.32 + Math.sin(t * 0.23 + seed * 5.1) * 0.18;
