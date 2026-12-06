import { describe, expect, it } from 'vitest';
import { saveProfile } from '../core/profiles';
import { MemoryStore } from '../testing/memoryStore';
import { boardSummary, dailyBoardKey, standing, submitBest, top } from './dailyBoard';

const day = 20261205;

async function board(): Promise<MemoryStore> {
  const store = new MemoryStore();
  await submitBest(store, day, 't2_alice', 300);
  await submitBest(store, day, 't2_bob', 500);
  await submitBest(store, day, 't2_carl', 300);
  await saveProfile(store, { userId: 't2_bob', name: 'bob', avatar: undefined }, 0);
  return store;
}

describe('the board of a day', () => {
  it('keeps the best score of a player for a month', async () => {
    const store = await board();

    expect(await submitBest(store, day, 't2_alice', 200)).toEqual({ best: 300, improved: false });
    expect(await submitBest(store, day, 't2_alice', 300)).toEqual({ best: 300, improved: false });
    expect(await submitBest(store, day, 't2_alice', 700)).toEqual({ best: 700, improved: true });
    expect(store.ttls.get(dailyBoardKey(day))).toBe(30 * 24 * 3600);
  });

  it('places a score after the better ones, ties share the place', async () => {
    const store = await board();

    expect(await standing(store, day, 500)).toEqual({ place: 1, players: 3 });
    expect(await standing(store, day, 300)).toEqual({ place: 2, players: 3 });
    expect(await standing(store, day, 299)).toEqual({ place: 4, players: 3 });
    expect(await standing(store, 20261206, 1)).toEqual({ place: 1, players: 0 });
  });

  it('lists the best players with their names, the id without a profile', async () => {
    const store = await board();

    expect(await top(store, day, 2)).toEqual([
      { userId: 't2_bob', name: 'bob', score: 500 },
      { userId: 't2_carl', name: 't2_carl', score: 300 },
    ]);
    expect(await boardSummary(store, day)).toEqual({ players: 3, best: 500 });
    expect(await boardSummary(store, 20261206)).toEqual({ players: 0, best: undefined });
  });

  it('refuses a score that is not a whole number', async () => {
    await expect(submitBest(new MemoryStore(), day, 't2_alice', 1.5)).rejects.toThrow('whole number');
  });
});
