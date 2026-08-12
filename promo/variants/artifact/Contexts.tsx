import React from 'react';
import { C, FONT, WORKL } from './theme';

/**
 * The hold. Behind a band that does not move, the work area cuts through the things a
 * day actually looks like — light, dark, dense, empty, hot, cold.
 *
 * Each screen gets six to thirteen frames, so it has to read as a *kind* of screen
 * instantly. They are abstract — colour, structure and density, not twenty half-built
 * applications — but dense enough that the eye files each one as "a program" before the
 * cut. Light and dark alternate hard: the band is the only thing that never flinches.
 */

const rnd = (s: number) => {
  const x = Math.sin(s * 91.7 + 13.3) * 43758.5453;
  return x - Math.floor(x);
};

const W = WORKL.w;
const H = WORKL.h;

const Field: React.FC<{ bg: string; children?: React.ReactNode }> = ({ bg, children }) => (
  <div style={{ position: 'absolute', inset: 0, background: bg, overflow: 'hidden' }}>
    {children}
  </div>
);

const Box: React.FC<{
  l: number;
  t: number;
  w: number;
  h: number;
  bg: string;
  r?: number;
  border?: string;
}> = ({ l, t, w, h, bg, r = 0, border }) => (
  <div
    style={{
      position: 'absolute',
      left: l,
      top: t,
      width: w,
      height: h,
      background: bg,
      borderRadius: r,
      border: border ? `1px solid ${border}` : undefined,
    }}
  />
);

/** Rows of text-shaped bars. The universal signal for "this screen has words on it". */
const Rows: React.FC<{
  l: number;
  t: number;
  w: number;
  n: number;
  c: string;
  step?: number;
  hh?: number;
  seed?: number;
}> = ({ l, t, w, n, c, step = 26, hh = 10, seed = 1 }) => (
  <>
    {Array.from({ length: n }).map((_, i) => (
      <div
        key={i}
        style={{
          position: 'absolute',
          left: l,
          top: t + i * step,
          width: w * (0.32 + rnd(seed + i) * 0.66),
          height: hh,
          borderRadius: hh / 2,
          background: c,
        }}
      />
    ))}
  </>
);

const Toolbar: React.FC<{ bg: string; chip: string; h?: number }> = ({
  bg,
  chip,
  h = 54,
}) => (
  <>
    <Box l={0} t={0} w={W} h={h} bg={bg} />
    {Array.from({ length: 5 }).map((_, i) => (
      <Box
        key={i}
        l={30 + i * 74}
        t={h / 2 - 9}
        w={54}
        h={18}
        bg={chip}
        r={9}
      />
    ))}
  </>
);

const Sidebar: React.FC<{ w: number; bg: string; chip: string }> = ({ w, bg, chip }) => (
  <>
    <Box l={0} t={0} w={w} h={H} bg={bg} />
    {Array.from({ length: 8 }).map((_, i) => (
      <Box key={i} l={26} t={40 + i * 52} w={w - 70} h={14} bg={chip} r={7} />
    ))}
  </>
);

const Bars: React.FC<{ l: number; t: number; w: number; h: number; c: string; hot: string }> = ({
  l,
  t,
  w,
  h,
  c,
  hot,
}) => (
  <div
    style={{
      position: 'absolute',
      left: l,
      top: t,
      width: w,
      height: h,
      display: 'flex',
      alignItems: 'flex-end',
      gap: 14,
    }}
  >
    {Array.from({ length: 14 }).map((_, i) => (
      <div
        key={i}
        style={{
          flex: 1,
          height: `${14 + rnd(i * 7 + 3) * 86}%`,
          background: i % 5 === 3 ? hot : c,
          borderRadius: '3px 3px 0 0',
        }}
      />
    ))}
  </div>
);

const Wave: React.FC<{ c: string }> = ({ c }) => (
  <div
    style={{
      position: 'absolute',
      left: 90,
      right: 90,
      top: H / 2 - 90,
      height: 180,
      display: 'flex',
      alignItems: 'center',
      gap: 6,
    }}
  >
    {Array.from({ length: 96 }).map((_, i) => (
      <div
        key={i}
        style={{
          flex: 1,
          height: `${8 + Math.abs(Math.sin(i / 4.5)) * rnd(i) * 96}%`,
          background: c,
          borderRadius: 2,
        }}
      />
    ))}
  </div>
);

const GridLines: React.FC<{ c: string; step: number }> = ({ c, step }) => (
  <div
    style={{
      position: 'absolute',
      inset: 0,
      backgroundImage: `linear-gradient(${c} 1px, transparent 1px), linear-gradient(90deg, ${c} 1px, transparent 1px)`,
      backgroundSize: `${step}px ${step}px`,
    }}
  />
);

/** 22 screens, ordered so light and dark slam against each other. Pure. */
export const Context: React.FC<{ i: number }> = ({ i }) => {
  switch (i % 22) {
    // 0 — dark editor
    case 0:
      return (
        <Field bg="#0C0F16">
          <Sidebar w={230} bg="#0A0D12" chip="#1C2431" />
          <Rows l={280} t={44} w={780} n={17} c="#26354A" step={34} seed={2} />
          <Box l={W - 190} t={30} w={150} h={H - 70} bg="#11161F" r={4} />
        </Field>
      );

    // 1 — a white document
    case 1:
      return (
        <Field bg="#EEF0F3">
          <Box l={W / 2 - 380} t={-30} w={760} h={H + 60} bg="#FFFFFF" />
          <Rows l={W / 2 - 310} t={70} w={620} n={13} c="#D6DAE1" step={38} hh={12} seed={9} />
        </Field>
      );

    // 2 — video, letterboxed
    case 2:
      return (
        <Field bg="#020304">
          <Box
            l={0}
            t={78}
            w={W}
            h={H - 200}
            bg="radial-gradient(700px 340px at 38% 45%, #2E4763, #0A1018 70%)"
          />
          <Box l={90} t={H - 74} w={W - 180} h={6} bg="#1E2A38" r={3} />
          <Box l={90} t={H - 74} w={(W - 180) * 0.42} h={6} bg="#5C8FD6" r={3} />
        </Field>
      );

    // 3 — bright spreadsheet
    case 3:
      return (
        <Field bg="#FFFFFF">
          <Box l={0} t={0} w={W} h={46} bg="#1E7B54" />
          <GridLines c="#E3E7EC" step={58} />
          {Array.from({ length: 9 }).map((_, k) => (
            <Box key={k} l={70 + k * 174} t={122} w={90} h={12} bg="#C3CAD4" r={6} />
          ))}
          <Box l={70} t={300} w={340} h={200} bg="#EAF1FA" r={4} border="#CBD9E8" />
        </Field>
      );

    // 4 — dark dashboard
    case 4:
      return (
        <Field bg="#080B11">
          <Box l={60} t={44} w={760} h={300} bg="#10151E" r={8} border="#1B222E" />
          <Bars l={100} t={90} w={680} h={210} c="#1E2836" hot="#3E6EA8" />
          <Box l={860} t={44} w={380} h={300} bg="#10151E" r={8} border="#1B222E" />
          <Box l={1280} t={44} w={W - 1340} h={300} bg="#10151E" r={8} border="#1B222E" />
          <Box l={60} t={384} w={W - 120} h={H - 440} bg="#0D1219" r={8} border="#1B222E" />
          <Rows l={100} t={424} w={900} n={5} c="#1E2836" step={38} seed={4} />
        </Field>
      );

    // 5 — a game, saturated
    case 5:
      return (
        <Field bg="#0A0410">
          <Box
            l={0}
            t={0}
            w={W}
            h={H}
            bg="radial-gradient(760px 420px at 30% 62%, #7B2CBF66, transparent), radial-gradient(680px 380px at 76% 30%, #12B8C066, transparent)"
          />
          <Box l={54} t={H - 108} w={330} h={20} bg="#E8447A" r={10} />
          <Box l={54} t={H - 74} w={210} h={14} bg="#38D6E8" r={7} />
          <Box l={W - 260} t={44} w={200} h={16} bg="#FFFFFF33" r={8} />
        </Field>
      );

    // 6 — light browser
    case 6:
      return (
        <Field bg="#FAFBFC">
          <Toolbar bg="#EDEFF2" chip="#D3D8DF" />
          <Box
            l={110}
            t={104}
            w={W - 220}
            h={230}
            bg="linear-gradient(120deg,#9AB6D6,#CBD9E6)"
            r={8}
          />
          <Rows l={110} t={376} w={620} n={5} c="#DDE1E7" step={34} hh={12} seed={12} />
          <Rows l={860} t={376} w={620} n={5} c="#DDE1E7" step={34} hh={12} seed={20} />
        </Field>
      );

    // 7 — terminal
    case 7:
      return (
        <Field bg="#04070A">
          {Array.from({ length: 15 }).map((_, k) => (
            <React.Fragment key={k}>
              <Box l={54} t={38 + k * 40} w={16} h={10} bg="#3E7A57" r={2} />
              <Box
                l={88}
                t={38 + k * 40}
                w={140 + rnd(k * 5) * 900}
                h={10}
                bg={rnd(k * 3) > 0.72 ? '#2C5A78' : '#1D3243'}
                r={5}
              />
            </React.Fragment>
          ))}
        </Field>
      );

    // 8 — a photograph
    case 8:
      return (
        <Field bg="linear-gradient(165deg,#F0A15E 0%,#B7563F 42%,#2A1622 100%)">
          <Box
            l={0}
            t={H * 0.52}
            w={W}
            h={H * 0.48}
            bg="linear-gradient(180deg,#1B1018,#070508)"
          />
          <Box l={W * 0.62} t={70} w={120} h={120} bg="#FFE0AE" r={999} />
        </Field>
      );

    // 9 — light file explorer
    case 9:
      return (
        <Field bg="#FFFFFF">
          <Sidebar w={280} bg="#F3F4F7" chip="#D9DDE4" />
          <Box l={280} t={0} w={W - 280} h={52} bg="#F8F9FB" />
          {Array.from({ length: 11 }).map((_, k) => (
            <React.Fragment key={k}>
              <Box l={330} t={80 + k * 52} w={22} h={22} bg="#B9C4D2" r={4} />
              <Box
                l={380}
                t={86 + k * 52}
                w={260 + rnd(k * 9) * 520}
                h={12}
                bg="#E1E5EA"
                r={6}
              />
            </React.Fragment>
          ))}
        </Field>
      );

    // 10 — a dark map
    case 10:
      return (
        <Field bg="#070D0C">
          <GridLines c="rgba(70,180,140,0.09)" step={58} />
          <Box
            l={0}
            t={0}
            w={W}
            h={H}
            bg="radial-gradient(600px 340px at 62% 40%, rgba(60,170,130,0.16), transparent)"
          />
          <Box l={180} t={120} w={900} h={5} bg="#2C6E55" r={3} />
          <Box l={640} t={120} w={5} h={420} bg="#2C6E55" r={3} />
          <Box l={640} t={430} w={620} h={5} bg="#3E8F6E" r={3} />
        </Field>
      );

    // 11 — a bright deck
    case 11:
      return (
        <Field bg="#F5F6F8">
          <Box l={W / 2 - 520} t={40} w={1040} h={H - 110} bg="#FFFFFF" r={6} />
          <Box l={W / 2 - 440} t={110} w={520} h={34} bg="#2C3E58" r={4} />
          <Box
            l={W / 2 - 440}
            t={200}
            w={880}
            h={220}
            bg="linear-gradient(110deg,#FF964D,#E8447A)"
            r={6}
          />
          <Rows l={W / 2 - 440} t={462} w={700} n={3} c="#D8DCE3" step={34} hh={12} seed={30} />
        </Field>
      );

    // 12 — messages
    case 12:
      return (
        <Field bg="#0B0E14">
          <Sidebar w={300} bg="#090C11" chip="#1A2130" />
          {Array.from({ length: 7 }).map((_, k) => (
            <Box
              key={k}
              l={k % 2 ? W - 560 : 360}
              t={40 + k * 88}
              w={300 + rnd(k * 4) * 180}
              h={62}
              bg={k % 2 ? '#22405F' : '#161B25'}
              r={14}
            />
          ))}
        </Field>
      );

    // 13 — blueprint
    case 13:
      return (
        <Field bg="#071022">
          <GridLines c="rgba(90,150,230,0.12)" step={40} />
          <Box l={220} t={90} w={720} h={440} bg="transparent" border="#4E86C8" />
          <Box l={340} t={190} w={340} h={220} bg="transparent" border="#4E86C8" />
          <Box l={1050} t={140} w={420} h={340} bg="transparent" border="#4E86C8" r={999} />
        </Field>
      );

    // 14 — a white gallery
    case 14:
      return (
        <Field bg="#FFFFFF">
          {Array.from({ length: 12 }).map((_, k) => (
            <Box
              key={k}
              l={70 + (k % 6) * 272}
              t={70 + Math.floor(k / 6) * 272}
              w={232
              }
              h={232}
              bg={k % 4 === 1 ? '#DCE3EA' : k % 4 === 2 ? '#E8E2DA' : '#E4E6EA'}
              r={6}
            />
          ))}
        </Field>
      );

    // 15 — audio
    case 15:
      return (
        <Field bg="#0D0716">
          <Wave c="#8B5CF6" />
          <Box l={90} t={70} w={300} h={16} bg="#2A1D45" r={8} />
        </Field>
      );

    // 16 — light mail
    case 16:
      return (
        <Field bg="#FCFCFD">
          <Box l={0} t={0} w={W} h={58} bg="#F0F2F5" />
          {Array.from({ length: 9 }).map((_, k) => (
            <React.Fragment key={k}>
              <Box l={70} t={92 + k * 62} w={40} h={40} bg="#CED6E0" r={999} />
              <Box l={140} t={98 + k * 62} w={200} h={12} bg="#C8CFD8" r={6} />
              <Box
                l={380}
                t={98 + k * 62}
                w={400 + rnd(k * 11) * 700}
                h={12}
                bg="#E3E7EC"
                r={6}
              />
            </React.Fragment>
          ))}
        </Field>
      );

    // 17 — a 3D viewport
    case 17:
      return (
        <Field bg="#101318">
          <GridLines c="rgba(255,255,255,0.05)" step={52} />
          <Box
            l={W / 2 - 230}
            t={H / 2 - 170}
            w={460}
            h={340}
            bg="linear-gradient(140deg,#3A4658,#1A202A)"
            r={6}
          />
          <Box l={40} t={40} w={180} h={H - 80} bg="#0C0F14" r={6} border="#1C2330" />
        </Field>
      );

    // 18 — a warm photo
    case 18:
      return (
        <Field bg="linear-gradient(150deg,#123B52 0%,#2E7A8C 40%,#DCC58A 100%)">
          <Box
            l={0}
            t={0}
            w={W}
            h={H}
            bg="radial-gradient(500px 300px at 78% 24%, #FFFFFF44, transparent)"
          />
        </Field>
      );

    // 19 — a light editor
    case 19:
      return (
        <Field bg="#FDFDFE">
          <Sidebar w={230} bg="#F4F5F8" chip="#DCE0E7" />
          <Rows l={280} t={44} w={780} n={17} c="#DEE3EA" step={34} seed={6} />
        </Field>
      );

    // 20 — everything at once
    case 20:
      return (
        <Field bg="#0A0C12">
          {Array.from({ length: 6 }).map((_, k) => (
            <div
              key={k}
              style={{
                position: 'absolute',
                left: 60 + k * 210,
                top: 40 + (k % 3) * 120,
                width: 620,
                height: 380,
                background: '#161A23',
                border: '1px solid #242A36',
                borderRadius: 8,
                boxShadow: '0 26px 60px rgba(0,0,0,0.55)',
              }}
            >
              <div style={{ height: 34, background: '#1E2330' }} />
            </div>
          ))}
        </Field>
      );

    // 21 — the calm one it settles on
    default:
      return (
        <Field bg="linear-gradient(168deg,#101823 0%,#0A0D14 55%,#07090D 100%)">
          <Box
            l={0}
            t={0}
            w={W}
            h={H}
            bg="radial-gradient(900px 420px at 30% 18%, rgba(70,110,180,0.14), transparent)"
          />
        </Field>
      );
  }
};

/** The calm desktop the film opens on. */
export const Desk: React.FC<{ lit?: number }> = ({ lit = 1 }) => (
  <div
    style={{
      position: 'absolute',
      inset: 0,
      background: `linear-gradient(168deg, #12161F 0%, ${C.desk} 46%, #090B10 100%)`,
      opacity: lit,
    }}
  >
    <div
      style={{
        position: 'absolute',
        inset: 0,
        background:
          'radial-gradient(1100px 520px at 26% 8%, rgba(88,120,190,0.10), transparent 70%)',
      }}
    />
    <div
      style={{
        position: 'absolute',
        left: 60,
        bottom: 46,
        fontFamily: FONT.mono,
        fontSize: 15,
        letterSpacing: 4,
        color: 'rgba(255,255,255,0.05)',
      }}
    >
      · · ·
    </div>
  </div>
);
