import { Composition } from "remotion";
import { HowTo, totalFrames } from "./HowTo";

export const RemotionRoot: React.FC = () => (
  <Composition id="SolidSyncHowTo" component={HowTo} durationInFrames={totalFrames()} fps={30} width={1920} height={1080} />
);
