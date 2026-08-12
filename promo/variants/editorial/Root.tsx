import React from 'react';
import { Composition } from 'remotion';
import { Editorial } from './Editorial';
import { Probe } from './probe';
import { DURATION, FPS, H, W } from './theme';

export const Root: React.FC = () => {
  return (
    <>
      <Composition
        id="Editorial"
        component={Editorial}
        durationInFrames={DURATION}
        fps={FPS}
        width={W}
        height={H}
      />
      <Composition
        id="Probe"
        component={Probe}
        durationInFrames={30}
        fps={FPS}
        width={W}
        height={H}
      />
    </>
  );
};
