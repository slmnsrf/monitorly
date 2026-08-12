import React from 'react';
import { AbsoluteFill, Img, staticFile, useCurrentFrame } from 'remotion';
import { C, CH, COLS, CW, ROWS, x, y } from './grid';
import { T, Block } from './Type';

/** Throwaway: proves the ruler, the font, the glyph coverage and the asset path. */
export const Probe: React.FC = () => {
  const frame = useCurrentFrame();
  const vlines = [];
  for (let c = 0; c <= COLS; c += 1) {
    vlines.push(
      <div
        key={'v' + c}
        style={{
          position: 'absolute',
          left: x(c),
          top: 0,
          width: 1,
          height: 1080,
          background: c % 4 === 0 ? '#2a3542' : '#141a21',
        }}
      />
    );
  }
  for (let r = 0; r <= ROWS; r += 1) {
    vlines.push(
      <div
        key={'h' + r}
        style={{
          position: 'absolute',
          left: 0,
          top: y(r),
          height: 1,
          width: 1920,
          background: r % 4 === 0 ? '#2a3542' : '#141a21',
        }}
      />
    );
  }

  return (
    <AbsoluteFill style={{ background: C.bg }}>
      {vlines}
      {/* s=1: 80 chars must span exactly 80 columns */}
      <T col={0} row={1} s={1}>
        {'MMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMM'}
      </T>
      <T col={0} row={2} s={1} color={C.mid}>
        {'0123456789+123456789+123456789+123456789+123456789+123456789+123456789+123456789'}
      </T>
      {/* s=2: 40 chars must span exactly 80 columns */}
      <T col={0} row={4} s={2}>
        {'MMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMMM'}
      </T>
      {/* s=4: 20 chars must span exactly 80 columns */}
      <T col={0} row={7} s={4} weight={300}>
        {'MMMMMMMMMMMMMMMMMMMM'}
      </T>
      <T col={0} row={11} s={4} weight={200}>
        {'WINDOWS OVERLAP.'}
      </T>
      <T col={0} row={15} s={4} weight={300}>
        {'SO THIS IS NOT ONE.'}
      </T>
      {/* glyph coverage test */}
      <T col={0} row={19} s={1} color={C.warm}>
        {'İZMİR 32.6°  50°  1,860 MHZ  21.2/32 GB  ▁▂▃▄▅▆▇█  ->  ALT+TAB'}
      </T>
      <T col={0} row={20} s={1} color={C.rule} weight={600}>
        {'SHAppBarMessage(ABM_NEW) ABM_SETPOS ABE_BOTTOM  weight600'}
      </T>
      <T col={0} row={21} s={1} color={C.mid} weight={200}>
        {'weight200 ExtraLight  weight300 Light  weight350 SemiLight'}
      </T>
      {/* asset resolves? native size must be exactly 45 x 4 cells */}
      <Img
        src={staticFile('shots/band.png')}
        style={{ position: 'absolute', left: x(2), top: y(23), width: CW * 45, height: CH * 4 }}
      />
      <Block col={50} row={23} w={4} h={4} color={C.rule} opacity={0.3} />
      <T col={56} row={24} s={1} color={C.mid}>
        {'band.png = 45 x 4 cells'}
      </T>
      <T col={79} row={0} s={1} color={C.dim} right>
        {`f${frame}`}
      </T>
    </AbsoluteFill>
  );
};
