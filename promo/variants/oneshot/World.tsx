import React from 'react';
import { Img, staticFile } from 'remotion';
import { C, MONO, DOCK } from './theme';
import { Y, COL } from './layout';
import { speed } from './camera';
import { Disp, Mono, Slab, SlabWord, clamp01, ease, tick } from './bits';

// The column the camera falls down. World coordinates, y downward, x = 0 is centre.
// Read it top to bottom and it is the README's argument, in order, once.

const Readout: React.FC<{ frame: number }> = ({ frame }) => {
  // the numbers are the capture's own numbers, moving the way they really move: slowly,
  // by one, and never far. By the time the real band arrives at the end the viewer has
  // been reading its contents at a hundred times the size for half a minute.
  const t = tick(frame, 34, ['50', '50', '51', '50', '49', '50']);
  const load = tick(frame, 13, ['10.0', '12.4', '9.1', '14.2', '11.6', '8.3']);
  const ghz = tick(frame, 27, ['4.32', '4.11', '4.48', '3.96']);
  const gpu = tick(frame, 41, ['51', '52', '51', '50']);
  const gload = tick(frame, 17, ['7.0', '6.2', '9.4', '7.8']);
  return (
    <>
      <div
        style={{
          position: 'absolute',
          left: -700,
          top: -230,
          width: 1400,
          height: 470,
          border: `4px solid ${C.ink22}`,
          background: C.ground,
        }}
      />
      <Mono x={-660} y={-176} size={34} anchor="l" color={C.ink45}>
        CPU
      </Mono>
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: 0,
          transform: 'translate(-50%, -50%)',
          fontFamily: MONO,
          fontWeight: 600,
          fontSize: 300,
          letterSpacing: -14,
          color: C.ink,
          whiteSpace: 'pre',
        }}
      >
        {t}°
      </div>
      <Mono x={-660} y={-62} size={92} anchor="l" color={C.ink70} track={-0.02}>
        {load}%
      </Mono>
      <Mono x={-660} y={36} size={38} anchor="l" color={C.ink45}>
        {ghz} GHz
      </Mono>
      <Mono x={660} y={-176} size={34} anchor="r" color={C.ink45}>
        GPU
      </Mono>
      <Mono x={660} y={-62} size={92} anchor="r" color={C.ink70} track={-0.02}>
        {gload}%
      </Mono>
      <Mono x={660} y={36} size={38} anchor="r" color={C.ink45}>
        {gpu}° · 1,860 MHz
      </Mono>
      <Mono x={0} y={178} size={38} color={C.ink45}>
        MEMORY 21.2 / 32 GB · DISK · NETWORK
      </Mono>
    </>
  );
};

export const World: React.FC<{ frame: number }> = ({ frame }) => {
  // the windows that bury it, at 3.3s, 3.7s, 4.1s
  const b1 = ease(frame, 100, 18);
  const b2 = ease(frame, 112, 20);
  const b3 = ease(frame, 124, 18);

  // The ladder. Rungs get closer together and darker the nearer the floor is, so the
  // plunge reads as an approach even in the seconds before the line is in shot. And they
  // go blue on the way down, because what you are falling towards is Monitorly.
  const rungs: Array<{ y: number; a: number; w: number; blue: number }> = [];
  {
    let y = Y.ladderTop;
    let gap = 190;
    while (y < Y.floor - 30) {
      const p = (y - Y.ladderTop) / (Y.floor - Y.ladderTop);
      rungs.push({ y, a: 0.1 + p * 0.34, w: 1500 + p * 1400, blue: p });
      gap = 190 - p * 120;
      y += gap;
    }
  }
  // A rung is not a rule on a page, it is a thing going past at fifty pixels a frame.
  // Stretching it by the camera's own speed is the shutter doing what a shutter does,
  // and it is the difference between lined paper and a fall.
  const smear = Math.abs(speed(frame));
  // they are motion, not furniture: once the fall stops they go
  const rungFade = 1 - ease(frame, DOCK, 12);

  const ticks: number[] = [];
  for (let y = -700; y < Y.card + 900; y += 130) ticks.push(y);

  const blueIn = clamp01((frame - 462) / 20);
  const appbarIn = ease(frame, DOCK + 2, 11);

  return (
    <>
      {/* the ruler down the side — one continuous element, first frame to last */}
      <div
        style={{
          position: 'absolute',
          left: -900,
          top: -760,
          width: 3,
          height: Y.card + 1700,
          background: C.ink10,
        }}
      />
      {ticks.map((y) => (
        <div
          key={y}
          style={{
            position: 'absolute',
            left: -900,
            top: y,
            width: y % 650 === 0 ? 40 : 18,
            height: 3,
            background: C.ink10,
          }}
        />
      ))}

      {/* ------------------------------------------------------------------ 0.0s */}
      <Mono y={Y.caption} size={46} color={C.ink45}>
        A SYSTEM MONITOR ON YOUR SECOND SCREEN
      </Mono>
      <Readout frame={frame} />

      {/* 3.3s — the first window you open. It does not ask. */}
      {b1 > 0 ? (
        <Slab x={-1760 + b1 * 940} y={-360} w={1520} h={760} title="inbox" size={34} />
      ) : null}
      {b2 > 0 ? (
        <Slab
          x={520 - b2 * 1080}
          y={-190}
          w={1580}
          h={820}
          title="a browser"
          size={34}
          fill={C.slabDark}
        />
      ) : null}
      {b3 > 0 ? (
        <Slab
          x={-1090 + b3 * 210}
          y={-40}
          w={1780}
          h={800}
          title="the thing you actually opened"
          size={34}
          fill={C.slabMid}
        />
      ) : null}

      {/* ------------------------------------------------------------------ 7.0s */}
      <Disp y={Y.buries - 250} size={230}>
        THE FIRST
      </Disp>
      <SlabWord y={Y.buries} size={230}>
        WINDOW
      </SlabWord>
      <Disp y={Y.buries + 252} size={230}>
        YOU OPEN BURIES IT.
      </Disp>

      {/* ------------------------------------------------------------------ 9.4s */}
      <Disp y={Y.pinned - 340} size={186}>
        PIN IT ON TOP INSTEAD
      </Disp>
      <Disp y={Y.pinned - 118} size={186}>
        AND IT IS IN THE WAY OF
      </Disp>
      <Disp y={Y.pinned + 260} size={440}>
        EVERYTHING
      </Disp>
      {/* the monitor, pinned, sitting on the word and wrecking it */}
      <div style={{ position: 'absolute', left: 130, top: Y.pinned + 250 }}>
        <div style={{ position: 'absolute', left: 0, top: 0, transform: 'scale(0.74)' }}>
          <div
            style={{
              position: 'absolute',
              left: -724,
              top: -254,
              width: 1448,
              height: 518,
              background: 'rgba(14,17,22,0.20)',
              transform: 'translate(30px, 30px)',
            }}
          />
          <Readout frame={frame} />
        </div>
      </div>

      {/* ------------------------------------------------------------------ 13.6s
          The thesis, colossal, and demonstrated rather than stated: the word WINDOWS is
          built as a window, and it is covering the word OVERLAP. */}
      <Disp x={430} y={Y.thesis + 210} size={880}>
        OVERLAP
      </Disp>
      <SlabWord x={-540} y={Y.thesis - 300} size={880} pad={0.12} fill={C.slabDark}>
        WINDOWS
      </SlabWord>
      {/* centred and sized to survive every zoom the camera passes through on its way
          out of this beat — a caption that fits at z 0.335 and overflows at z 0.65 is a
          caption that ruins a frame you did not think to look at */}
      <Mono y={Y.thesis + 900} size={104} color={C.ink70} track={0.04}>
        that is not a flaw in the app.
      </Mono>
      <Mono y={Y.thesis + 1040} size={104} color={C.ink70} track={0.04}>
        overlapping is what a window is for.
      </Mono>

      {/* ------------------------------------------------------------------ 15.8s
          The turn. The first colour in the film, seventeen seconds in. */}
      <Disp y={Y.turn - 150} size={215}>
        SO MONITORLY IS NOT
      </Disp>
      <SlabWord y={Y.turn + 108} size={215} fill={blueIn > 0.5 ? C.blue : C.slabDark}>
        A WINDOW.
      </SlabWord>

      {/* ------------------------------------------------------------------ 17.6s
          The plunge. Nothing to read — a ladder closing up under you and, at the very
          last moment, an edge. */}
      {rungFade > 0
        ? rungs.map((r) => {
            const h = 6 + r.blue * 6 + smear * 0.95;
            return (
              <div
                key={r.y}
                style={{
                  position: 'absolute',
                  left: -r.w / 2,
                  top: r.y - h / 2,
                  width: r.w,
                  height: h,
                  background:
                    r.blue > 0.4
                      ? `rgba(29,95,224,${(r.a + 0.08) * rungFade})`
                      : `rgba(14,17,22,${r.a * rungFade})`,
                }}
              />
            );
          })
        : null}
      <Mono x={-820} y={Y.ladderTop + 300} size={52} anchor="l" color={C.ink45}>
        IT RESERVES A STRIP OF THE SCREEN
      </Mono>

      {/* the edge, before it is handed to screen space at the dock */}
      {frame < DOCK ? (
        <>
          <div
            style={{
              position: 'absolute',
              left: -4000,
              top: Y.floor - 11,
              width: 8000,
              height: 11,
              background: C.blueLit,
            }}
          />
          <div
            style={{
              position: 'absolute',
              left: -4000,
              top: Y.floor,
              width: 8000,
              height: 1600,
              background: C.strip,
            }}
          />
        </>
      ) : null}

      {/* ------------------------------------------------------------------ 20.3s
          Landed. Everything from here happens above the line, because that is the
          product. */}
      {/* The whole block sits high enough that its last line clears the line by fifty
          pixels. Nothing in this film is allowed to be sliced by the edge — that is the
          one rule the product has. */}
      <div style={{ opacity: appbarIn }}>
        <Disp y={Y.appbar - 190} size={250}>
          THE SCREEN
        </Disp>
        <Disp y={Y.appbar + 70} size={250}>
          ENDS <span style={{ color: C.blue }}>HERE.</span>
        </Disp>
        {/* sized so that the first window to maximize covers it completely */}
        <Mono y={Y.appbar + 270} size={40} color={C.ink45}>
          A WINDOWS APPBAR — THE MECHANISM THE TASKBAR USES
        </Mono>
        <Mono y={Y.appbar + 370} size={36} color="rgba(14,17,22,0.34)">
          EVERY CELL IS A SMALL HTML PAGE
        </Mono>
      </div>

      {/* ------------------------------------------------------------------ 26.2s
          The windows lift off it and it has not moved. */}
      <Disp y={Y.card} size={205}>
        NOTHING COVERS IT.
      </Disp>
      <Mono y={Y.card + 145} size={38} color={C.ink45}>
        NOTHING HAS TO MOVE · IT NEVER TAKES FOCUS · IT IS NOT IN ALT+TAB
      </Mono>
      <div
        style={{
          position: 'absolute',
          left: -COL,
          top: Y.card + 235,
          width: COL * 2,
          height: 3,
          background: C.ink22,
        }}
      />
      <Img
        src={staticFile('shots/icon.png')}
        style={{
          position: 'absolute',
          left: -710,
          top: Y.card + 293,
          width: 172,
          height: 172,
        }}
      />
      <Disp x={70} y={Y.card + 380} size={252}>
        MONITORLY
      </Disp>
      <Mono y={Y.card + 530} size={46} color={C.blue} track={0.08}>
        github.com/slmnsrf/monitorly
      </Mono>
      <Mono y={Y.card + 604} size={33} color={C.ink45}>
        FREE · OPEN SOURCE · NEVER RUNS AS ADMINISTRATOR
      </Mono>
    </>
  );
};
