import React from 'react';
import { Composition } from 'remotion';
import { OneShot } from './OneShot';
import { SheetA, SheetB, SheetC } from './Sheet';
import { W, H, FPS, DUR } from './theme';

export const RemotionRoot: React.FC = () => (
  <>
    <Composition id="OneShot" component={OneShot} durationInFrames={DUR} fps={FPS} width={W} height={H} />
    <Composition id="SheetA" component={SheetA} durationInFrames={1} fps={FPS} width={W} height={H} />
    <Composition id="SheetB" component={SheetB} durationInFrames={1} fps={FPS} width={W} height={H} />
    <Composition id="SheetC" component={SheetC} durationInFrames={1} fps={FPS} width={W} height={H} />
  </>
);
