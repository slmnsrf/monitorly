import React from 'react';
import { Img, staticFile } from 'remotion';
import { C, LINE_Y, STRIP_H, BAND_SCALE, DOCK, W, MONO, DISPLAY } from './theme';
import { clamp01, ease, slamIn } from './bits';

// Everything here is pinned to the frame, not to the world, and only exists from the
// dock onward. That handover is the whole film in one line of code: up to frame DOCK the
// edge is a thing the camera is falling towards; after it, the edge is a property of the
// screen and the world just slides past behind it.

/** the reserved strip, before anything is drawn in it */
const Hatch: React.FC<{ t: number }> = ({ t }) => {
  const bars: React.ReactNode[] = [];
  for (let i = -6; i < 44; i++) {
    bars.push(
      <div
        key={i}
        style={{
          position: 'absolute',
          left: i * 52,
          top: -40,
          width: 22,
          height: STRIP_H + 90,
          background: 'rgba(78,155,250,0.30)',
          transform: 'skewX(-32deg)',
        }}
      />,
    );
  }
  return (
    <div
      style={{
        position: 'absolute',
        left: 0,
        top: LINE_Y,
        width: W,
        height: STRIP_H,
        overflow: 'hidden',
        background: '#10131A',
        opacity: t,
      }}
    >
      {bars}
    </div>
  );
};

export const Band: React.FC<{ frame: number }> = ({ frame }) => {
  // the strip is reserved first and filled second, which is the actual order of events
  // no fade on the reserve: the world's own strip was there the frame before, so this
  // has to be opaque from the first frame or the handover shows
  const reserved = frame >= DOCK ? 1 : 0;
  const lit = ease(frame, DOCK + 24, 15);
  const flare = (at: number) => clamp01((3 - Math.abs(frame - at)) / 3);
  const hit = Math.max(flare(DOCK), flare(658) * 0.7, flare(708) * 0.7, flare(758) * 0.85);
  return (
    <>
      <Hatch t={reserved * (1 - lit)} />
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: LINE_Y,
          width: W,
          height: STRIP_H,
          background: C.strip,
          overflow: 'hidden',
          opacity: reserved * lit,
        }}
      >
        <Img
          src={staticFile('shots/band.png')}
          style={{
            position: 'absolute',
            left: -10 * BAND_SCALE,
            top: -10 * BAND_SCALE,
            width: 1080 * BAND_SCALE,
          }}
        />
      </div>
      {/* the edge itself. It takes the hit — every time something lands on it, it flares
          white for two frames, and then it is a blue line again and nothing has moved. */}
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: LINE_Y - 9 - hit * 7,
          width: W,
          height: 9 + hit * 14,
          // the lit accent, not the ink blue: this edge belongs to the product sitting
          // thirty pixels below it, and a second blue butted against the capture reads
          // as two objects instead of one
          background: hit > 0.4 ? '#FFFFFF' : C.blueLit,
          opacity: reserved,
        }}
      />
    </>
  );
};

type Max = {
  at: number;
  x: number;
  w: number;
  title: string;
  fill: string;
  word: string;
  wx: number;
  wy: number;
  size: number;
};

// Three windows do the thing windows do, in rhythm, and every one of them finds the same
// floor. They carry the sentence so there is something to read while they are in the way.
const MAXED: Max[] = [
  // wide enough to swallow the whole line of type behind it: a window that leaves a
  // legible sliver of what it covers is not covering it, it is just standing next to it
  { at: 640, x: 0, w: 1700, title: 'a window', fill: C.slabMid, word: 'MAXIMIZE', wx: 430, wy: 300, size: 200 },
  {
    at: 690,
    x: 850,
    w: 1070,
    title: 'another one',
    fill: C.slab,
    word: 'ANYTHING',
    wx: 535,
    wy: 450,
    size: 200,
  },
  {
    at: 740,
    x: 0,
    w: 1920,
    title: 'and one more',
    fill: C.slabDark,
    word: 'THEY ALL STOP.',
    wx: 960,
    wy: 560,
    size: 210,
  },
];

/** Three windows maximize, in rhythm, and every one of them stops on the line. */
export const Maximized: React.FC<{ frame: number }> = ({ frame }) => {
  const lift = ease(frame, 786, 22);
  return (
    <div style={{ position: 'absolute', left: 0, top: 0, width: W, height: LINE_Y }}>
      {MAXED.map((m, i) => {
        const drop = slamIn(frame, m.at, 18);
        if (drop <= 0) return null;
        const y = -LINE_Y - 40 + drop * (LINE_Y + 40);
        const away = lift * (LINE_Y + 120) * (1 + i * 0.12);
        return (
          <div
            key={m.title}
            style={{
              position: 'absolute',
              left: m.x,
              top: y - away,
              width: m.w,
              height: LINE_Y + 40,
              background: m.fill,
              boxShadow: '0 26px 0 rgba(14,17,22,0.16)',
              overflow: 'hidden',
            }}
          >
            <div style={{ height: 72, background: 'rgba(14,17,22,0.18)', position: 'relative' }}>
              <div
                style={{
                  position: 'absolute',
                  left: 30,
                  top: '50%',
                  transform: 'translateY(-50%)',
                  fontFamily: MONO,
                  fontWeight: 600,
                  fontSize: 32,
                  letterSpacing: 5,
                  color: 'rgba(255,255,255,0.78)',
                }}
              >
                {m.title}
              </div>
              <div
                style={{
                  position: 'absolute',
                  right: 28,
                  top: '50%',
                  transform: 'translateY(-50%)',
                  display: 'flex',
                  gap: 18,
                }}
              >
                {[0, 1, 2].map((k) => (
                  <div key={k} style={{ width: 20, height: 4, background: 'rgba(255,255,255,0.55)' }} />
                ))}
              </div>
            </div>
            <div
              style={{
                position: 'absolute',
                left: m.wx,
                top: m.wy,
                transform: 'translate(-50%, -50%)',
                fontFamily: DISPLAY,
                fontSize: m.size,
                lineHeight: 0.84,
                letterSpacing: m.size * -0.012,
                color: C.slabInk,
                whiteSpace: 'pre',
                opacity: ease(frame, m.at + 16, 8),
              }}
            >
              {m.word}
            </div>
          </div>
        );
      })}
    </div>
  );
};
