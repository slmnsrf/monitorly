import React from 'react';
import { Composition } from 'remotion';
import { W, H } from './theme';
import { Probe } from './Probe';
import { Film } from './Film';
import { Sheet } from './Sheet';

export const Root: React.FC = () => {
  return (
    <>
      <Composition
        id="TypeOnly"
        component={Film}
        durationInFrames={900}
        fps={30}
        width={W}
        height={H}
      />
      <Composition id="Probe" component={Probe} durationInFrames={5} fps={30} width={W} height={H} />
      <Composition id="Sheet" component={Sheet} durationInFrames={1} fps={30} width={1920} height={810} />
    </>
  );
};
