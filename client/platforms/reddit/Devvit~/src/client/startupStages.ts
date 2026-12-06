// The stages of the startup of the game shown by the bar of the poster: the files of Unity (the progress of their download),
// the engine (createUnityInstance resolved), then the stages a game may report itself (a jslib of the game ->
// globalThis.devvitStartupStage of loader.ts): the content directories, the meta, and the first frame of the first screen,
// when the poster goes away. A game that reports none hides the poster by window.loadingScreen.hide(). The bar only moves
// forward.

export type GameStage = 'content' | 'meta' | 'ready';

// The share of the bar the download of the files takes; the rest goes to the stages.
export const FILES_SHARE = 0.35;

const STAGES: Record<GameStage | 'engine', number> = {
  engine: 0.55,
  content: 0.7,
  meta: 0.85,
  ready: 1,
};

export function isGameStage(name: string): name is GameStage {
  return name === 'content' || name === 'meta' || name === 'ready';
}

// The bar for the download progress of createUnityInstance (0..1).
export function filesProgress(value: number): number {
  return Math.min(Math.max(value, 0), 1) * FILES_SHARE;
}

export function stageProgress(stage: GameStage | 'engine'): number {
  return STAGES[stage];
}
