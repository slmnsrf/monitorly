import React from 'react';
import { Composition } from 'remotion';
import { Probe } from './Probe';
import { Terminal } from './Terminal';

export const Root: React.FC = () => (
  <>
    <Composition
      id="Terminal"
      component={Terminal}
      durationInFrames={900}
      fps={30}
      width={1920}
      height={1080}
    />
    <Composition id="Probe" component={Probe} durationInFrames={60} fps={30} width={1920} height={1080} />
  </>
);
