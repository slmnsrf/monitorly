import React from 'react';
import { C, DISPLAY, MONO } from './theme';

// Pure helpers. Nothing in here is a hook, on purpose: the film calls them from inside
// maps and conditionals all day, and a hook whose call count moves between frames kills
// the render.

export const clamp01 = (t: number) => (t < 0 ? 0 : t > 1 ? 1 : t);

/** 0 -> 1 across [delay, delay+over), eased out. The film's default arrival. */
export const ease = (frame: number, delay: number, over: number) => {
  const t = clamp01((frame - delay) / over);
  return 1 - Math.pow(1 - t, 3);
};

/** 0 -> 1 -> 0, a window of attention */
export const pulse = (frame: number, from: number, to: number, fade = 8) =>
  clamp01((frame - from) / fade) * clamp01((to - frame) / fade);

/** heavy arrival: no overshoot, just gathers speed and arrives hard. */
export const slamIn = (frame: number, delay: number, over: number) =>
  Math.pow(clamp01((frame - delay) / over), 2.4);

export const mix = (a: number, b: number, t: number) => a + (b - a) * clamp01(t);

/** deterministic tick, so digits move without ever being random between renders */
export const tick = <T,>(frame: number, period: number, values: T[]): T =>
  values[Math.floor(Math.max(0, frame) / period) % values.length];

type Anchor = 'c' | 'l' | 'r';

type BoxProps = {
  x?: number;
  y: number;
  anchor?: Anchor;
  children?: React.ReactNode;
  style?: React.CSSProperties;
};

const anchorX = (a: Anchor) => (a === 'c' ? '-50%' : a === 'l' ? '0%' : '-100%');

/** Display type — Impact, tight, ink on concrete. The falling voice of the film. */
export const Disp: React.FC<BoxProps & { size: number; color?: string; track?: number }> = ({
  x = 0,
  y,
  size,
  anchor = 'c',
  color = C.ink,
  track = -0.012,
  children,
  style,
}) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      transform: `translate(${anchorX(anchor)}, -50%)`,
      fontFamily: DISPLAY,
      fontSize: size,
      lineHeight: 0.84,
      letterSpacing: size * track,
      color,
      whiteSpace: 'pre',
      textAlign: anchor === 'c' ? 'center' : anchor === 'l' ? 'left' : 'right',
      ...style,
    }}
  >
    {children}
  </div>
);

/** Anything the machine says. Small, spaced, never shouting. */
export const Mono: React.FC<BoxProps & { size: number; color?: string; track?: number }> = ({
  x = 0,
  y,
  size,
  anchor = 'c',
  color = C.ink45,
  track = 0.14,
  children,
  style,
}) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      transform: `translate(${anchorX(anchor)}, -50%)`,
      fontFamily: MONO,
      fontWeight: 600,
      fontSize: size,
      lineHeight: 1.5,
      letterSpacing: size * track,
      color,
      whiteSpace: 'pre',
      textAlign: anchor === 'c' ? 'center' : anchor === 'l' ? 'left' : 'right',
      ...style,
    }}
  >
    {children}
  </div>
);

/** A window. In this film the word "window" is never typed — it is always built, as a
 *  filled slab with a hard shadow and light type, so that every time the film says the
 *  word it also does the thing. */
export const SlabWord: React.FC<{
  x?: number;
  y: number;
  size: number;
  pad?: number;
  children: React.ReactNode;
  shadow?: number;
  fill?: string;
  ink?: string;
  style?: React.CSSProperties;
}> = ({ x = 0, y, size, pad = 0.16, children, shadow = 1, fill = C.slab, ink = C.slabInk, style }) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      transform: 'translate(-50%, -50%)',
      background: fill,
      padding: `${size * pad * 0.62}px ${size * pad}px ${size * pad * 0.86}px`,
      boxShadow: shadow ? `${size * 0.055 * shadow}px ${size * 0.055 * shadow}px 0 rgba(14,17,22,0.18)` : 'none',
      fontFamily: DISPLAY,
      fontSize: size,
      lineHeight: 0.84,
      letterSpacing: size * -0.012,
      color: ink,
      whiteSpace: 'pre',
      ...style,
    }}
  >
    {children}
  </div>
);

/** A plain window: a rectangle with a title bar and a name, no content. */
export const Slab: React.FC<{
  x: number;
  y: number;
  w: number;
  h: number;
  title?: string;
  size?: number;
  fill?: string;
  shadow?: number;
  children?: React.ReactNode;
  style?: React.CSSProperties;
}> = ({ x, y, w, h, title, size = 30, fill = C.slab, shadow = 1, children, style }) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      width: w,
      height: h,
      background: fill,
      boxShadow: shadow ? `${22 * shadow}px ${22 * shadow}px 0 rgba(14,17,22,0.18)` : 'none',
      overflow: 'hidden',
      ...style,
    }}
  >
    <div style={{ height: size * 2.1, background: 'rgba(14,17,22,0.16)', position: 'relative' }}>
      <div
        style={{
          position: 'absolute',
          left: size * 0.9,
          top: '50%',
          transform: 'translateY(-50%)',
          fontFamily: MONO,
          fontWeight: 600,
          fontSize: size,
          letterSpacing: size * 0.16,
          color: 'rgba(255,255,255,0.72)',
          whiteSpace: 'pre',
        }}
      >
        {title}
      </div>
      <div
        style={{
          position: 'absolute',
          right: size * 0.9,
          top: '50%',
          transform: 'translateY(-50%)',
          display: 'flex',
          gap: size * 0.55,
        }}
      >
        {[0, 1, 2].map((i) => (
          <div
            key={i}
            style={{ width: size * 0.62, height: size * 0.12, background: 'rgba(255,255,255,0.5)' }}
          />
        ))}
      </div>
    </div>
    {children}
  </div>
);
