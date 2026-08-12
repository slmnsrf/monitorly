import React from 'react';
import { C, FONT } from './theme';

/** Deterministic noise. Same seed, same value, every frame — nothing may flicker. */
const rnd = (seed: number) => {
  const x = Math.sin(seed * 127.1 + 311.7) * 43758.5453;
  return x - Math.floor(x);
};

export type Kind = 'code' | 'browser' | 'sheet' | 'chart' | 'files' | 'term' | 'media';

// ---------------------------------------------------------------------------
// Caption buttons. Drawn, not set in an icon font — glyph fallbacks in headless
// Chrome are a good way to ship a video full of tofu.
// ---------------------------------------------------------------------------

const Caption: React.FC<{ scale?: number }> = ({ scale = 1 }) => {
  const s = 10 * scale;
  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 30 * scale }}>
      <div style={{ width: s, height: 1.5, background: C.winText }} />
      <div
        style={{
          width: s,
          height: s,
          border: `1.5px solid ${C.winText}`,
          borderRadius: 1.5,
        }}
      />
      <div style={{ position: 'relative', width: s, height: s }}>
        <div
          style={{
            position: 'absolute',
            top: s / 2,
            left: 0,
            width: s * 1.35,
            height: 1.5,
            background: C.winText,
            transform: 'rotate(45deg)',
            transformOrigin: 'left center',
          }}
        />
        <div
          style={{
            position: 'absolute',
            top: s / 2,
            left: 0,
            width: s * 1.35,
            height: 1.5,
            background: C.winText,
            transform: 'rotate(-45deg)',
            transformOrigin: 'left center',
          }}
        />
      </div>
    </div>
  );
};

// ---------------------------------------------------------------------------
// Window content. Abstract on purpose: these are not apps, they are "whatever you
// happened to open". Chunky enough to survive h264 at small sizes.
// ---------------------------------------------------------------------------

const Bar: React.FC<{ w: number; c?: string; h?: number }> = ({ w, c, h = 9 }) => (
  <div style={{ width: w, height: h, borderRadius: 2, background: c ?? C.winTextDim }} />
);

const Content: React.FC<{ kind: Kind; seed: number; w: number; h: number }> = ({
  kind,
  seed,
  w,
  h,
}) => {
  if (kind === 'code') {
    const rows = Math.max(4, Math.floor((h - 40) / 30));
    return (
      <div style={{ padding: '22px 0 0 0', display: 'flex', gap: 22 }}>
        <div style={{ width: 46, textAlign: 'right', flexShrink: 0 }}>
          {Array.from({ length: rows }).map((_, i) => (
            <div
              key={i}
              style={{
                height: 30,
                color: C.winTextDim,
                fontFamily: FONT.mono,
                fontSize: 15,
                lineHeight: '30px',
              }}
            >
              {i + 1}
            </div>
          ))}
        </div>
        <div style={{ flex: 1 }}>
          {Array.from({ length: rows }).map((_, i) => {
            const r = rnd(seed + i);
            const indent = Math.floor(rnd(seed + i * 3) * 3) * 26;
            return (
              <div
                key={i}
                style={{
                  height: 30,
                  display: 'flex',
                  alignItems: 'center',
                  gap: 12,
                  paddingLeft: indent,
                }}
              >
                <Bar w={40 + r * 60} c={r > 0.66 ? '#4A5D7A' : C.winTextDim} />
                <Bar w={70 + rnd(seed + i * 7) * 150} />
                {r > 0.4 ? <Bar w={30 + rnd(seed + i * 11) * 90} c="#3E5140" /> : null}
              </div>
            );
          })}
        </div>
      </div>
    );
  }

  if (kind === 'browser') {
    return (
      <div>
        <div
          style={{
            height: 44,
            display: 'flex',
            alignItems: 'center',
            gap: 14,
            padding: '0 22px',
            borderBottom: `1px solid ${C.winEdge}`,
          }}
        >
          <div
            style={{
              width: 220,
              height: 26,
              borderRadius: 13,
              background: C.winEdge,
            }}
          />
          <Bar w={120} h={8} />
        </div>
        <div style={{ padding: 28 }}>
          <div
            style={{
              height: Math.min(190, h * 0.34),
              borderRadius: 6,
              background: 'linear-gradient(120deg,#1F2733,#2A2230)',
              marginBottom: 24,
            }}
          />
          {Array.from({ length: Math.max(2, Math.floor((h - 260) / 26)) }).map((_, i) => (
            <div key={i} style={{ marginBottom: 14 }}>
              <Bar w={(w - 80) * (0.5 + rnd(seed + i) * 0.45)} h={8} />
            </div>
          ))}
        </div>
      </div>
    );
  }

  if (kind === 'sheet') {
    const cols = Math.floor(w / 122);
    const rows = Math.floor((h - 20) / 40);
    return (
      <div style={{ padding: 0 }}>
        {Array.from({ length: rows }).map((_, r) => (
          <div key={r} style={{ display: 'flex', height: 40 }}>
            {Array.from({ length: cols }).map((_, c2) => {
              const v = rnd(seed + r * 31 + c2 * 7);
              return (
                <div
                  key={c2}
                  style={{
                    width: 122,
                    height: 40,
                    borderRight: `1px solid ${C.winEdge}`,
                    borderBottom: `1px solid ${C.winEdge}`,
                    display: 'flex',
                    alignItems: 'center',
                    paddingLeft: 14,
                  }}
                >
                  {v > 0.35 ? (
                    <Bar
                      w={26 + v * 62}
                      h={8}
                      c={v > 0.9 ? '#5A6B4E' : C.winTextDim}
                    />
                  ) : null}
                </div>
              );
            })}
          </div>
        ))}
      </div>
    );
  }

  if (kind === 'chart') {
    const n = Math.max(6, Math.floor(w / 74));
    return (
      <div
        style={{
          padding: 34,
          height: h - 68,
          display: 'flex',
          alignItems: 'flex-end',
          gap: 16,
          borderBottom: `1px solid ${C.winEdge}`,
        }}
      >
        {Array.from({ length: n }).map((_, i) => (
          <div
            key={i}
            style={{
              flex: 1,
              height: `${18 + rnd(seed + i * 13) * 78}%`,
              background: i % 4 === 3 ? '#3B5170' : C.winEdge,
              borderRadius: '3px 3px 0 0',
            }}
          />
        ))}
      </div>
    );
  }

  if (kind === 'files') {
    const rows = Math.max(3, Math.floor((h - 30) / 44));
    return (
      <div style={{ display: 'flex', height: h }}>
        <div
          style={{
            width: 210,
            borderRight: `1px solid ${C.winEdge}`,
            padding: '20px 18px',
          }}
        >
          {Array.from({ length: 6 }).map((_, i) => (
            <div key={i} style={{ display: 'flex', gap: 12, marginBottom: 20 }}>
              <div
                style={{ width: 14, height: 14, borderRadius: 3, background: C.winEdge }}
              />
              <Bar w={70 + rnd(seed + i) * 70} h={8} />
            </div>
          ))}
        </div>
        <div style={{ flex: 1, padding: '14px 0' }}>
          {Array.from({ length: rows }).map((_, i) => (
            <div
              key={i}
              style={{
                height: 44,
                display: 'flex',
                alignItems: 'center',
                gap: 18,
                padding: '0 26px',
                background: i % 2 ? 'rgba(255,255,255,0.014)' : 'transparent',
              }}
            >
              <div
                style={{ width: 16, height: 16, borderRadius: 3, background: '#3A4152' }}
              />
              <Bar w={130 + rnd(seed + i * 5) * 220} h={8} />
              <div style={{ flex: 1 }} />
              <Bar w={70} h={8} c={C.winTextDim} />
            </div>
          ))}
        </div>
      </div>
    );
  }

  if (kind === 'term') {
    const rows = Math.max(3, Math.floor((h - 34) / 27));
    return (
      <div style={{ padding: '18px 26px', fontFamily: FONT.mono, fontSize: 15 }}>
        {Array.from({ length: rows }).map((_, i) => {
          const r = rnd(seed + i * 17);
          return (
            <div
              key={i}
              style={{ height: 27, display: 'flex', alignItems: 'center', gap: 12 }}
            >
              <span style={{ color: '#4E6B57' }}>&gt;</span>
              <Bar w={90 + r * 300} h={8} c={r > 0.75 ? '#4A5D7A' : C.winTextDim} />
            </div>
          );
        })}
      </div>
    );
  }

  // media
  return (
    <div
      style={{
        height: h,
        background:
          'radial-gradient(700px 420px at 30% 30%, #22304A 0%, #14161E 60%, #0E1015 100%)',
      }}
    />
  );
};

// ---------------------------------------------------------------------------

export type Win = {
  x: number;
  y: number;
  w: number;
  h: number;
  title: string;
  kind: Kind;
  seed: number;
  maximized?: boolean;
};

export const WindowFrame: React.FC<{
  win: Win;
  opacity?: number;
  /** dim = it is not the active window; Windows greys inactive titles. */
  dim?: number;
  children?: React.ReactNode;
}> = ({ win, opacity = 1, dim = 0, children }) => {
  const r = win.maximized ? 0 : 9;
  return (
    <div
      style={{
        position: 'absolute',
        left: win.x,
        top: win.y,
        width: win.w,
        height: win.h,
        opacity,
        borderRadius: r,
        background: C.win,
        border: `1px solid ${C.winEdge}`,
        boxShadow: win.maximized
          ? 'none'
          : '0 30px 70px rgba(0,0,0,0.62), 0 4px 14px rgba(0,0,0,0.5)',
        overflow: 'hidden',
      }}
    >
      {/* title bar */}
      <div
        style={{
          height: 46,
          background: C.winBar,
          borderBottom: `1px solid ${C.winEdge}`,
          display: 'flex',
          alignItems: 'center',
          padding: '0 22px',
          gap: 14,
        }}
      >
        <div
          style={{
            width: 16,
            height: 16,
            borderRadius: 3.5,
            background: '#3D4657',
            opacity: 1 - dim * 0.4,
          }}
        />
        <div
          style={{
            fontFamily: FONT.ui,
            fontSize: 15,
            color: dim > 0.5 ? C.winTextDim : '#A9AFBC',
            letterSpacing: 0.1,
          }}
        >
          {win.title}
        </div>
        <div style={{ flex: 1 }} />
        <Caption />
      </div>
      <div style={{ height: win.h - 46, overflow: 'hidden', position: 'relative' }}>
        <Content kind={win.kind} seed={win.seed} w={win.w} h={win.h - 46} />
        {children}
      </div>
    </div>
  );
};
