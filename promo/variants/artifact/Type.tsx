import React from 'react';
import { BANDL, C, FONT, WORKL } from './theme';

/**
 * All type in this film hangs from one line: the lower edge of the band. Windows stop
 * there and so does the typography — the layout obeys the same law the product does.
 */
export const BOUNDARY = BANDL.h;

/**
 * The scrim covers the work area and stops at the boundary — the film's own titles are
 * subject to the same rule as everything else, and the band is never dimmed for a caption.
 */
export const Scrim: React.FC<{ o: number }> = ({ o }) => (
  <div
    style={{
      position: 'absolute',
      left: WORKL.x,
      top: WORKL.y,
      width: WORKL.w,
      height: WORKL.h,
      background: 'rgba(4,5,8,0.93)',
      opacity: o,
    }}
  />
);

/**
 * The statement card. Rises from below and its cap-height lands flush against the
 * boundary — the type arrives the way the windows do, and is stopped by the same edge.
 */
export const Statement: React.FC<{
  text: string;
  o: number;
  rise: number;
  kicker?: string;
  size?: number;
  tone?: string;
}> = ({ text, o, rise, kicker, size = 150, tone = C.ink }) => (
  <div
    style={{
      position: 'absolute',
      left: 96,
      top: BOUNDARY + 92 + (1 - rise) * 70,
      opacity: o,
    }}
  >
    {kicker ? (
      <div
        style={{
          fontFamily: FONT.mono,
          fontSize: 20,
          letterSpacing: 5,
          color: C.blue,
          marginBottom: 26,
          textTransform: 'uppercase',
        }}
      >
        {kicker}
      </div>
    ) : null}
    <div
      style={{
        fontFamily: FONT.display,
        fontWeight: 600,
        fontStretch: '75%',
        fontSize: size,
        lineHeight: 0.9,
        letterSpacing: -1,
        color: tone,
        textTransform: 'uppercase',
        whiteSpace: 'pre-line',
      }}
    >
      {text}
    </div>
  </div>
);

/** The one place the film is allowed prose: the mechanism, stated plainly. */
export const Mechanism: React.FC<{ o: number; lines: string[] }> = ({ o, lines }) => (
  <div
    style={{
      position: 'absolute',
      left: 100,
      top: WORKL.y + WORKL.h - 150,
      opacity: o,
      maxWidth: 1180,
    }}
  >
    <div
      style={{
        width: 54,
        height: 2,
        background: C.blue,
        marginBottom: 22,
      }}
    />
    {lines.map((l, i) => (
      <div
        key={i}
        style={{
          fontFamily: FONT.ui,
          fontSize: 27,
          lineHeight: 1.5,
          color: i === 0 ? C.ink : C.inkDim,
          letterSpacing: 0.2,
        }}
      >
        {l}
      </div>
    ))}
  </div>
);

/**
 * Diegetic label — the words Windows itself would put on screen. The film never
 * narrates; it quotes the operating system.
 */
export const SysLabel: React.FC<{
  text: string;
  x: number;
  y: number;
  o: number;
  accent?: boolean;
}> = ({ text, x, y, o, accent }) => (
  <div
    style={{
      position: 'absolute',
      left: x,
      top: y,
      opacity: o,
      display: 'flex',
      alignItems: 'center',
      gap: 12,
      padding: '11px 18px',
      borderRadius: 7,
      background: 'rgba(16,18,24,0.94)',
      border: `1px solid ${accent ? C.blueDim : C.winEdge}`,
      boxShadow: '0 12px 34px rgba(0,0,0,0.55)',
      fontFamily: FONT.ui,
      fontSize: 21,
      color: accent ? C.blue : '#B7BDC9',
      whiteSpace: 'nowrap',
    }}
  >
    {text}
  </div>
);

/** The boundary itself, lit. The edge Windows now treats as the end of the screen. */
export const BoundaryLine: React.FC<{ o: number; grow: number }> = ({ o, grow }) => (
  <div
    style={{
      position: 'absolute',
      left: BANDL.w / 2 - (BANDL.w * grow) / 2,
      top: BOUNDARY - 1,
      width: BANDL.w * grow,
      height: 2,
      background: C.blue,
      opacity: o,
      boxShadow: `0 0 22px ${C.blue}, 0 0 60px rgba(88,166,255,0.45)`,
    }}
  />
);

/** A mouse pointer, drawn. It only ever does one thing: fail to click the band. */
export const Cursor: React.FC<{ x: number; y: number; o: number }> = ({ x, y, o }) => (
  <svg
    width={30}
    height={44}
    viewBox="0 0 30 44"
    style={{ position: 'absolute', left: x, top: y, opacity: o }}
  >
    <path
      d="M2 2 L2 32 L9.5 25 L14.5 36 L19.5 33.5 L14.5 23 L24 22.5 Z"
      fill="#FFFFFF"
      stroke="#0A0B10"
      strokeWidth={2.2}
      strokeLinejoin="round"
    />
  </svg>
);
