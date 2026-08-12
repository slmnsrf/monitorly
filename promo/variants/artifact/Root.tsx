import { Composition } from 'remotion';
import { Artifact } from './Artifact';
import { DURATION, FPS, FRAME } from './theme';

export const Root: React.FC = () => (
  <Composition
    id="Artifact"
    component={Artifact}
    durationInFrames={DURATION}
    fps={FPS}
    width={FRAME.w}
    height={FRAME.h}
  />
);
