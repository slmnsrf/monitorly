import React from 'react';
import { CW, CH, MONO, size, x, y, C } from './grid';

/**
 * One string, laid on the ruler. Each character gets its own fixed-width box, so the
 * ruler is enforced by layout rather than inferred from a font metric — no drift,
 * whatever Cascadia's advance actually is.
 */
export const T: React.FC<{
  col: number;
  row: number;
  s?: number;
  children: string;
  color?: string;
  weight?: number;
  opacity?: number;
  /** right-align the string so it ENDS at `col` */
  right?: boolean;
  letter?: number;
  /** show only the first n characters — a hard machine cut-in, never a slide */
  reveal?: number;
}> = ({
  col,
  row,
  s = 1,
  children,
  color = C.text,
  weight = 300,
  opacity = 1,
  right = false,
  letter = 0,
  reveal,
}) => {
  const chars = children.split('');
  const shown = reveal === undefined ? chars.length : Math.max(0, Math.floor(reveal));
  const w = CW * s + letter;
  const startCol = right ? col - chars.length * s : col;
  return (
    <div
      style={{
        position: 'absolute',
        left: x(startCol) - (right ? letter * chars.length : 0),
        top: y(row),
        height: CH * s,
        fontFamily: MONO,
        fontSize: size(s),
        fontWeight: weight,
        lineHeight: `${CH * s}px`,
        color,
        opacity,
        whiteSpace: 'pre',
        display: 'flex',
      }}
    >
      {chars.map((ch, i) => (
        <span
          key={i}
          style={{
            display: 'inline-block',
            width: w,
            textAlign: 'center',
            flex: '0 0 auto',
            opacity: i < shown ? 1 : 0,
          }}
        >
          {ch}
        </span>
      ))}
    </div>
  );
};

/** A block of cells — this is what an occluding window is made of. */
export const Block: React.FC<{
  col: number;
  row: number;
  w: number;
  h: number;
  color: string;
  opacity?: number;
  z?: number;
}> = ({ col, row, w, h, color, opacity = 1, z }) => (
  <div
    style={{
      position: 'absolute',
      left: x(col),
      top: y(row),
      width: CW * w,
      height: CH * h,
      background: color,
      opacity,
      zIndex: z,
    }}
  />
);

/** The blinking cursor. One cell. */
export const Caret: React.FC<{ col: number; row: number; s?: number; frame: number; color?: string }> = ({
  col,
  row,
  s = 1,
  frame,
  color = C.rule,
}) => (
  <div
    style={{
      position: 'absolute',
      left: x(col),
      top: y(row) + CH * s * 0.16,
      width: CW * s,
      height: CH * s * 0.72,
      background: color,
      opacity: frame % 30 < 16 ? 1 : 0,
    }}
  />
);
