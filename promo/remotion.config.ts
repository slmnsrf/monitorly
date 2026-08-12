import { Config } from '@remotion/cli/config';

Config.setVideoImageFormat('jpeg');
Config.setOverwriteOutput(true);

// The screenshots in the video are real captures of the app, and a low-quality scale would
// show it. 1 is native 1920x1080.
Config.setScale(1);
