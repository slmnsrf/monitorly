import { Composition } from 'remotion';
import { GridFrame } from './GridFrame';
import { DURATION, FPS } from './layout';

export const Root: React.FC = () => {
  return (
    <Composition
      id="GridFrame"
      component={GridFrame}
      durationInFrames={DURATION}
      fps={FPS}
      width={1920}
      height={1080}
    />
  );
};
