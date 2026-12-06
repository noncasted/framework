import { describe, expect, it } from 'vitest';
import { FILES_SHARE, filesProgress, isGameStage, stageProgress } from './startupStages';

describe('startupStages', () => {
  it('gives the download a part of the bar', () => {
    expect(filesProgress(0)).toBe(0);
    expect(filesProgress(1)).toBe(FILES_SHARE);
    expect(filesProgress(2)).toBe(FILES_SHARE);
  });

  it('moves forward stage by stage up to the full bar', () => {
    const order = ['engine', 'content', 'meta', 'ready'] as const;
    const values = order.map(stageProgress);
    expect(values[0]).toBeGreaterThan(FILES_SHARE);
    for (let i = 1; i < values.length; i++) expect(values[i]).toBeGreaterThan(values[i - 1]!);
    expect(stageProgress('ready')).toBe(1);
  });

  it('knows only the stages of the game', () => {
    expect(isGameStage('meta')).toBe(true);
    expect(isGameStage('engine')).toBe(false);
    expect(isGameStage('menu')).toBe(false);
  });
});
