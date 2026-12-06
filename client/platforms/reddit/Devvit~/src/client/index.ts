// The page side of the kit: `@noncasted/devvit-kit/client`. A game calls `runPage` from its script.ts (and `runSplash`
// from the script of its splash, when PLAY opens the game in the expanded view).
export { installBridge, MAX_SHARE_DATA, type DevvitEffects } from './bridge';
export { canvasPixelRatio, type PixelRatioLimits } from './canvasPixelRatio';
export { startEarlyRequests, type EarlyAnswer, type EarlyRequest } from './earlyRequests';
export { runPage, startUnity, type PageOptions } from './loader';
export { playTarget, type PlayDevice, type PlayTarget } from './playTarget';
export { installSplash, runSplash, type ExpandGame, type SplashDom, type SplashOptions } from './splash';
export { createPoster, installLoadingScreen, posterDom, type Poster, type PosterDom } from './poster';
