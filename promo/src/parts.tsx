import React from 'react';
import { Img, interpolate, spring, staticFile, useCurrentFrame, useVideoConfig } from 'remotion';
import { BAND_TOP, C, COND, F, H, LINE_Y, W } from './theme';

/**
 * Eased 0..1 over `over` frames starting at `delay`. Pure, so it is safe inside a loop or
 * a branch — which the hook below is not, and which is how the first render of this video
 * died: a hook whose call count changes between frames fails the render.
 */
export const ease = (frame: number, delay = 0, over = 18) =>
  interpolate(frame - delay, [0, over], [0, 1], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 3),
  });

/** Frames since the scene started, eased 0..1. Top level of a component only. */
export const useIn = (delay = 0, over = 18) => ease(useCurrentFrame(), delay, over);

/** A spring for things that should feel like objects rather than fades. */
export const usePop = (delay = 0, damping = 200) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();
  return spring({ frame: frame - delay, fps, config: { damping, mass: 0.7 } });
};

/**
 * A deterministic wobble for ticking digits: holds a value for `period` frames, then picks
 * another. Pure function of frame, which is what Remotion's parallel rendering requires —
 * Math.random() would tear between frames.
 */
export const wobble = (frame: number, seed: number, period: number, min: number, max: number) => {
  const step = Math.floor(frame / period) + seed * 97;
  const r = Math.abs(Math.sin(step * 127.1 + seed * 311.7) * 43758.5453) % 1;
  return min + r * (max - min);
};

/** What every scene is handed: the line on screen, and an optional second line under it. */
export type Beat = { text: string; sub?: string };

export const Bg: React.FC<{ children?: React.ReactNode }> = ({ children }) => (
  <div
    style={{
      position: 'absolute',
      inset: 0,
      background: `radial-gradient(130% 90% at 50% 0%, ${C.bgLift} 0%, ${C.bg} 60%)`,
      fontFamily: F.display,
      color: C.ink,
      overflow: 'hidden',
    }}
  >
    {children}
  </div>
);

/**
 * The running narration — one small line, lower left, built a word at a time so it arrives
 * at the pace of speech. There is no voiceover; these lines are it. They stay small because
 * the colossal type above them is the picture, not because they matter less.
 */
export const Caption: React.FC<Beat & { delay?: number; bottom?: number }> = ({
  text,
  sub,
  delay = 3,
  bottom = 96,
}) => {
  const frame = useCurrentFrame();
  const words = text.split(' ').filter(Boolean);

  return (
    <div style={{ position: 'absolute', left: 110, right: 110, bottom, zIndex: 40 }}>
      <div
        style={{
          fontFamily: F.display,
          fontSize: 44,
          fontWeight: 600,
          letterSpacing: 0.2,
          color: C.ink,
          textShadow: '0 3px 24px rgba(0,0,0,0.85)',
        }}
      >
        {words.map((word, i) => {
          const t = ease(frame, delay + i * 2, 10);
          return (
            <span
              key={`${word}-${i}`}
              style={{
                display: 'inline-block',
                marginRight: '0.28em',
                opacity: t,
                transform: `translateY(${(1 - t) * 16}px)`,
              }}
            >
              {word}
            </span>
          );
        })}
      </div>
      {sub ? (
        <div
          style={{
            marginTop: 10,
            fontFamily: F.display,
            fontWeight: 300,
            fontSize: 31,
            color: C.inkDim,
            opacity: ease(frame, delay + words.length * 2 + 4, 14),
            textShadow: '0 2px 18px rgba(0,0,0,0.85)',
          }}
        >
          {sub}
        </div>
      ) : null}
    </div>
  );
};

/** One row of the giant readout: dim label, bright ticking value, dim unit. */
const Row: React.FC<{
  label: string;
  value: string;
  unit?: string;
  tail?: string;
}> = ({ label, value, unit, tail }) => (
  <div style={{ display: 'flex', alignItems: 'baseline', whiteSpace: 'pre' }}>
    <span style={{ fontSize: 54, color: C.inkDim, width: 250, letterSpacing: 6 }}>{label}</span>
    <span style={{ fontSize: 148, color: C.ink, fontWeight: 350 }}>{value}</span>
    {unit ? <span style={{ fontSize: 60, color: C.inkDim, marginLeft: 14 }}>{unit}</span> : null}
    {tail ? <span style={{ fontSize: 44, color: C.inkFaint, marginLeft: 56 }}>{tail}</span> : null}
  </div>
);

/**
 * The protagonist: the band's own numbers at 100× scale, ticking. The values are the ones
 * in the real capture — CPU 50° 10%, GPU 51° 7%, 21.2/32 GB, 32.6° İzmir — so when the
 * band itself arrives in the reserved strip, the viewer has been watching its contents
 * all along. `panel` gives it an opaque body for the scenes where it must occlude things.
 */
export const Readout: React.FC<{ frame: number; panel?: boolean }> = ({ frame, panel }) => {
  const cpuLoad = wobble(frame, 1, 8, 9.2, 11.6).toFixed(1);
  const gpuLoad = wobble(frame, 2, 8, 6.2, 8.4).toFixed(1);
  const cpuTemp = Math.round(wobble(frame, 3, 14, 49.4, 51.4));
  const gpuTemp = Math.round(wobble(frame, 4, 16, 50.4, 52.4));

  return (
    <div
      style={{
        fontFamily: F.mono,
        display: 'flex',
        flexDirection: 'column',
        gap: 34,
        ...(panel
          ? {
              background: '#0A0D14',
              border: `1px solid ${C.slabEdge}`,
              borderRadius: 10,
              padding: '58px 84px',
              boxShadow: '0 30px 80px rgba(0,0,0,0.65)',
            }
          : null),
      }}
    >
      <Row label="CPU" value={`${cpuTemp}°`} unit={`${cpuLoad} %`} tail="4.32 GHz" />
      <Row label="GPU" value={`${gpuTemp}°`} unit={`${gpuLoad} %`} tail="1,860 MHz" />
      <Row label="MEM" value="21.2" unit="/ 32 GB" tail="32.6°  izmir" />
    </div>
  );
};

/**
 * A window, translated into typography: a box in a quiet grey with one giant lowercase
 * word in it and a whisper of titlebar. Enough furniture to read as a window at a glance,
 * nothing that reads as an illustration. The word sits under the titlebar — top-left like
 * a magnified document, or top-right when the scene needs the left side for the argument.
 */
export const Slab: React.FC<{
  x: number;
  y: number;
  w: number;
  h: number;
  word: string;
  tone?: string;
  z?: number;
  opacity?: number;
  wordSize?: number;
  corner?: 'tl' | 'tr';
}> = ({ x, y, w, h, word, tone = C.slab1, z = 1, opacity = 1, wordSize = 230, corner = 'tl' }) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      width: w,
      height: h,
      zIndex: z,
      opacity,
      background: tone,
      border: `1px solid ${C.slabEdge}`,
      boxShadow: '0 26px 70px rgba(0,0,0,0.7)',
      overflow: 'hidden',
    }}
  >
    <div
      style={{
        height: 42,
        background: C.slabTitle,
        borderBottom: `1px solid ${C.slabEdge}`,
        display: 'flex',
        alignItems: 'center',
        paddingLeft: 18,
        gap: 9,
      }}
    >
      {[0, 1, 2].map((i) => (
        <div key={i} style={{ width: 10, height: 10, borderRadius: 6, background: C.inkFaint }} />
      ))}
    </div>
    <div
      style={{
        position: 'absolute',
        ...(corner === 'tl' ? { left: 46 } : { right: 56 }),
        top: 58,
        ...COND,
        fontSize: wordSize,
        lineHeight: 1,
        letterSpacing: -2,
        color: C.slabInk,
        whiteSpace: 'nowrap',
        userSelect: 'none',
      }}
    >
      {word}
    </div>
  </div>
);

/** Deterministic star positions for extending the band's own starfield to full width. */
const STARS = Array.from({ length: 42 }).map((_, i) => {
  const r = (n: number) => Math.abs(Math.sin(i * 12.9898 + n * 78.233) * 43758.5453) % 1;
  return { x: r(1), y: r(2), size: 1 + r(3) * 1.8, phase: r(4) * Math.PI * 2, dim: 0.25 + r(5) * 0.5 };
});

/**
 * The reserved strip: the blue line, and beneath it the real capture of the running band.
 * The capture is 1080×160 with a 1px chrome border and 10px of physical screen edge at the
 * bottom; it is cropped to its content and the starfield's flat #121018 continues to the
 * right edge of the frame with its own quiet stars, so the strip reads as one native-
 * resolution band the full width of the screen.
 *
 * `line` draws the line 0..1; `rise` brings the band up from the bottom edge 0..1;
 * `pulse` is the glow the line gives off when a maximized window hits it.
 */
export const BandStrip: React.FC<{ line?: number; rise?: number; pulse?: number }> = ({
  line = 1,
  rise = 1,
  pulse = 0,
}) => {
  const frame = useCurrentFrame();
  const stripH = H - BAND_TOP; // 150

  return (
    <div style={{ position: 'absolute', inset: 0, zIndex: 30, pointerEvents: 'none' }}>
      {/* The band, sliding up from the physical bottom edge of the frame. */}
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: BAND_TOP + (1 - rise) * stripH,
          width: W,
          height: stripH,
          background: C.bandBg,
          overflow: 'hidden',
        }}
      >
        {/* Crop: 1px border left/top, and everything below y=149 (screen edge, black). */}
        <Img
          src={staticFile('shots/band.png')}
          style={{ position: 'absolute', left: -1, top: -1, width: 1080, height: 160 }}
        />
        {/* The starfield's background continues; a 60px fade hides the capture's edge. */}
        <div
          style={{
            position: 'absolute',
            left: 1018,
            top: 0,
            width: W - 1018,
            height: stripH,
            background: `linear-gradient(90deg, rgba(18,16,24,0) 0%, ${C.bandBg} 60px)`,
          }}
        />
        {STARS.map((s, i) => {
          const tw = s.dim * (0.6 + 0.4 * Math.sin(frame * 0.09 + s.phase));
          return (
            <div
              key={i}
              style={{
                position: 'absolute',
                left: 1080 + s.x * (W - 1120),
                top: 8 + s.y * (stripH - 20),
                width: s.size,
                height: s.size,
                borderRadius: 2,
                background: `rgba(214,222,240,${tw})`,
              }}
            />
          );
        })}
      </div>

      {/* The line. It arrives before the band does, because the reservation is the product. */}
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: LINE_Y,
          width: W * line,
          height: BAND_TOP - LINE_Y,
          background: C.accent,
          boxShadow: `0 0 ${18 + pulse * 46}px ${pulse > 0.02 ? C.accentGlow : C.accentSoft}, 0 0 ${6 + pulse * 18}px ${C.accentGlow}`,
        }}
      />
      {/* The moving head of the line while it draws. */}
      {line > 0.01 && line < 0.99 ? (
        <div
          style={{
            position: 'absolute',
            left: W * line - 5,
            top: LINE_Y - 4,
            width: 10,
            height: 11,
            borderRadius: 6,
            background: '#CDE4FF',
            boxShadow: `0 0 26px ${C.accentGlow}, 0 0 60px ${C.accentGlow}`,
          }}
        />
      ) : null}
    </div>
  );
};
