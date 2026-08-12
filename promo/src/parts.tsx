import React from 'react';
import { interpolate, spring, useCurrentFrame, useVideoConfig } from 'remotion';
import { C, F } from './theme';

/**
 * Eased 0..1 over `over` frames starting at `delay`. Pure, so it is safe inside a loop or a
 * branch — which the hook below is not, and which is how the first render of this video died:
 * a `grow > 0.98 ? useIn(...) : 0` changes the number of hooks between frames.
 */
export const ease = (frame: number, delay = 0, over = 18) =>
  interpolate(frame - delay, [0, over], [0, 1], {
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
    easing: (t) => 1 - Math.pow(1 - t, 3),
  });

/** Frames since a scene started, eased 0..1 over `over` frames. Top level of a component only. */
export const useIn = (delay = 0, over = 18) => ease(useCurrentFrame(), delay, over);

/** A spring for things that should feel like objects rather than fades. */
export const usePop = (delay = 0, damping = 200) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();
  return spring({ frame: frame - delay, fps, config: { damping, mass: 0.7 } });
};

export const Bg: React.FC<{ children?: React.ReactNode }> = ({ children }) => (
  <div
    style={{
      position: 'absolute',
      inset: 0,
      background: `radial-gradient(120% 80% at 50% 0%, ${C.bgLift} 0%, ${C.bg} 62%)`,
      fontFamily: F.text,
      color: C.ink,
      overflow: 'hidden',
    }}
  >
    {children}
  </div>
);

/** What every scene is handed: the line on screen, and an optional second line under it. */
export type Beat = { text: string; sub?: string };

/**
 * The line, set large and built a word at a time.
 *
 * There is no voiceover, so this is not a caption under a picture — it is the narration, and
 * it has to carry the same weight the voice used to. Hence the size, and hence the staggered
 * entrance: words arriving in sequence read at the pace of speech, which is what stops a
 * silent film feeling like a slideshow with subtitles.
 *
 * Bottom left rather than centred. Centred text pins the eye to the middle of the frame,
 * which is exactly where the picture is; off to one side, the two can be read together.
 */
export const Headline: React.FC<Beat & { delay?: number }> = ({ text, sub, delay = 1 }) => {
  const frame = useCurrentFrame();
  const words = text.split(' ');

  return (
    <div style={{ position: 'absolute', left: 118, right: 118, bottom: 92 }}>
      <div
        style={{
          fontFamily: F.display,
          fontSize: 64,
          fontWeight: 700,
          letterSpacing: -2.2,
          lineHeight: 1.12,
          color: C.ink,
          textShadow: '0 4px 30px rgba(0,0,0,0.8)',
        }}
      >
        {words.map((word, i) => {
          const t = ease(frame, delay + i * 2, 11);
          return (
            <span
              key={`${word}-${i}`}
              style={{
                display: 'inline-block',
                marginRight: '0.26em',
                opacity: t,
                // Up and into place, with the last of the travel spent easing rather than
                // arriving. A word that lands hard reads as a bounce, not as speech.
                transform: `translateY(${(1 - t) * 22}px)`,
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
            marginTop: 14,
            fontFamily: F.text,
            fontSize: 32,
            letterSpacing: -0.2,
            color: C.inkDim,
            opacity: ease(frame, delay + words.length * 2 + 3, 14),
            textShadow: '0 2px 20px rgba(0,0,0,0.8)',
          }}
        >
          {sub}
        </div>
      ) : null}
    </div>
  );
};

/** A word or two, set large. The beats the video is built around. */
export const Statement: React.FC<{
  lines: string[];
  accent?: string;
  delay?: number;
}> = ({ lines, accent = C.ink, delay = 0 }) => {
  const frame = useCurrentFrame();

  return (
    <div
      style={{
        position: 'absolute',
        inset: 0,
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        gap: 6,
        paddingBottom: 120,
      }}
    >
      {lines.map((line, i) => {
        const t = ease(frame, delay + i * 7, 22);
        return (
          <div
            key={line}
            style={{
              fontFamily: F.display,
              fontSize: 112,
              fontWeight: 700,
              letterSpacing: -3.5,
              color: i === lines.length - 1 ? accent : C.ink,
              opacity: t,
              transform: `translateY(${(1 - t) * 26}px)`,
            }}
          >
            {line}
          </div>
        );
      })}
    </div>
  );
};

/**
 * A monitor: bezel, screen, stand. Everything on a screen is drawn in its own coordinate
 * space via `children`, so a scene can place a window inside one without knowing where the
 * monitor ended up.
 */
export const Monitor: React.FC<{
  x: number;
  y: number;
  w: number;
  h: number;
  opacity?: number;
  glow?: string;
  children?: React.ReactNode;
}> = ({ x, y, w, h, opacity = 1, glow, children }) => (
  <div style={{ position: 'absolute', left: x, top: y, opacity }}>
    <div
      style={{
        width: w,
        height: h,
        borderRadius: 14,
        // A lit screen, not a hole cut in the background. Without the gradient the monitors
        // read as empty rectangles and the whole desk stops looking like a desk.
        background: `radial-gradient(120% 100% at 30% 0%, #12161F 0%, #080B11 70%)`,
        border: `3px solid ${C.surfaceEdge}`,
        boxShadow: glow
          ? `0 0 90px ${glow}, 0 30px 70px rgba(0,0,0,0.55)`
          : '0 30px 70px rgba(0,0,0,0.55)',
        overflow: 'hidden',
        position: 'relative',
      }}
    >
      {children}
    </div>

    {/* Stand. Two trapezoids' worth of shape from one neck and one foot. */}
    <div
      style={{
        width: 54,
        height: 30,
        margin: '0 auto',
        background: C.surfaceEdge,
        clipPath: 'polygon(22% 0, 78% 0, 100% 100%, 0 100%)',
      }}
    />
    <div
      style={{
        width: w * 0.34,
        height: 12,
        margin: '0 auto',
        borderRadius: 6,
        background: C.surfaceEdge,
      }}
    />
  </div>
);

/** A generic application window, for the scenes about windows getting in the way. */
export const Win: React.FC<{
  x: number;
  y: number;
  w: number;
  h: number;
  tint?: string;
  title?: string;
  lines?: number;
  z?: number;
  shadow?: boolean;
  opacity?: number;
}> = ({ x, y, w, h, tint = C.surface, title, lines = 5, z = 1, shadow = true, opacity = 1 }) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      width: w,
      height: h,
      zIndex: z,
      opacity,
      borderRadius: 8,
      background: tint,
      border: `1px solid ${C.surfaceEdge}`,
      boxShadow: shadow ? '0 18px 46px rgba(0,0,0,0.6)' : 'none',
      overflow: 'hidden',
    }}
  >
    <div
      style={{
        height: 26,
        background: 'rgba(255,255,255,0.045)',
        borderBottom: `1px solid ${C.surfaceEdge}`,
        display: 'flex',
        alignItems: 'center',
        paddingLeft: 10,
        gap: 6,
      }}
    >
      {[0, 1, 2].map((i) => (
        <div key={i} style={{ width: 7, height: 7, borderRadius: 4, background: C.inkFaint }} />
      ))}
      {title ? (
        <span style={{ marginLeft: 10, fontSize: 12, color: C.inkDim, fontFamily: F.text }}>
          {title}
        </span>
      ) : null}
    </div>

    <div style={{ padding: 14, display: 'flex', flexDirection: 'column', gap: 10 }}>
      {Array.from({ length: lines }).map((_, i) => (
        <div
          key={i}
          style={{
            height: 8,
            width: `${88 - ((i * 17) % 46)}%`,
            borderRadius: 4,
            background: 'rgba(255,255,255,0.07)',
          }}
        />
      ))}
    </div>
  </div>
);

/**
 * The floating monitoring widget the video opens with — deliberately generic, because the
 * point of the first three scenes is that this is what everyone already tries, not that any
 * particular tool is bad at it.
 */
export const Gadget: React.FC<{
  x: number;
  y: number;
  z?: number;
  lit?: boolean;
  opacity?: number;
  scale?: number;
}> = ({ x, y, z = 5, lit = false, opacity = 1, scale = 1 }) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      zIndex: z,
      opacity,
      transform: `scale(${scale})`,
      transformOrigin: 'center',
      width: 178,
      borderRadius: 8,
      background: 'rgba(14,17,23,0.94)',
      border: `1px solid ${lit ? C.warm : C.surfaceEdge}`,
      boxShadow: lit ? `0 0 30px ${C.warmGlow}, 0 14px 30px rgba(0,0,0,0.6)` : '0 10px 24px rgba(0,0,0,0.5)',
      padding: 11,
      display: 'flex',
      flexDirection: 'column',
      gap: 9,
    }}
  >
    {[
      ['CPU', '38%', 0.38],
      ['GPU', '61%', 0.61],
      ['RAM', '47%', 0.47],
    ].map(([label, value, fill]) => (
      <div key={label as string}>
        <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 4 }}>
          <span style={{ fontSize: 11, color: C.inkDim, letterSpacing: 0.8 }}>{label}</span>
          <span style={{ fontSize: 11, color: C.ink, fontFamily: F.mono }}>{value}</span>
        </div>
        <div style={{ height: 4, borderRadius: 2, background: 'rgba(255,255,255,0.08)' }}>
          <div
            style={{
              height: 4,
              borderRadius: 2,
              width: `${(fill as number) * 100}%`,
              background: lit ? C.warm : C.inkFaint,
            }}
          />
        </div>
      </div>
    ))}
  </div>
);

/** A small label with a leader line, for pointing at a thing on screen. */
export const Callout: React.FC<{
  x: number;
  y: number;
  text: string;
  delay: number;
  width?: number;
}> = ({ x, y, text, delay, width = 30 }) => {
  const t = useIn(delay, 14);
  return (
    <div
      style={{
        position: 'absolute',
        left: x,
        top: y,
        display: 'flex',
        alignItems: 'center',
        gap: 10,
        opacity: t,
        transform: `translateX(${(1 - t) * -10}px)`,
      }}
    >
      <div style={{ width: width * t, height: 2, background: C.accent, borderRadius: 1 }} />
      <span
        style={{
          fontFamily: F.text,
          fontSize: 21,
          color: C.ink,
          whiteSpace: 'nowrap',
          textShadow: '0 2px 12px rgba(0,0,0,0.8)',
        }}
      >
        {text}
      </span>
    </div>
  );
};
