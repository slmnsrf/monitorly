import React from 'react';
import { AbsoluteFill, staticFile, Img } from 'remotion';

const rows: Array<[string, string]> = [
  ['Sitka Banner', 'Everything covers everything.'],
  ['Sitka Display', 'Everything covers everything.'],
  ['Sitka Heading', 'Everything covers everything.'],
  ['Sitka Subheading', 'Everything covers everything.'],
  ['Sitka Text', 'Everything covers everything. 1234567890'],
  ['Sitka Small', 'Everything covers everything. 1234567890'],
  ['Georgia', 'Everything covers everything.'],
  ['Cascadia Mono', 'MONITORLY / No. 01 / 1234567890'],
  ['Bahnschrift Condensed', 'Everything covers everything.'],
];

export const Probe: React.FC = () => {
  return (
    <AbsoluteFill style={{ backgroundColor: '#F2EDE3', padding: 48 }}>
      {rows.map(([family, sample]) => (
        <div key={family} style={{ marginBottom: 14 }}>
          <div
            style={{
              fontFamily: 'Cascadia Mono',
              fontSize: 13,
              letterSpacing: 2,
              color: '#B23A2E',
              textTransform: 'uppercase',
            }}
          >
            {family}
          </div>
          <div style={{ fontFamily: family, fontSize: 40, color: '#16130F' }}>
            {sample}
          </div>
        </div>
      ))}
      <div style={{ position: 'absolute', bottom: 30, left: 48, width: 900 }}>
        <Img src={staticFile('shots/band.png')} style={{ width: 900 }} />
      </div>
      <div style={{ position: 'absolute', bottom: 30, right: 48 }}>
        <Img src={staticFile('shots/icon.png')} style={{ width: 96 }} />
      </div>
    </AbsoluteFill>
  );
};
