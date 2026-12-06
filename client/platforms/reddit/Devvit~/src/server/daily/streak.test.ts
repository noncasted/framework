import { describe, expect, it } from 'vitest';
import { MemoryStore } from '../testing/memoryStore';
import { loadStreak, recordStreakDay } from './streak';

const day = 24 * 3600;
const start = Date.parse('2026-12-05T10:00:00Z') / 1000;

describe('the streak', () => {
  it('counts a day once, the next day adds one', async () => {
    const store = new MemoryStore();

    expect(await recordStreakDay(store, 't2_alice', start)).toEqual({ streak: { count: 1, best: 1, today: true }, counted: true });
    expect(await recordStreakDay(store, 't2_alice', start + 60)).toEqual({ streak: { count: 1, best: 1, today: true }, counted: false });
    expect((await recordStreakDay(store, 't2_alice', start + day)).streak).toEqual({ count: 2, best: 2, today: true });
  });

  it('reads 0 after a missed day, starts again at 1 and keeps the best', async () => {
    const store = new MemoryStore();
    await recordStreakDay(store, 't2_alice', start);
    await recordStreakDay(store, 't2_alice', start + day);

    expect(await loadStreak(store, 't2_alice', start + 2 * day)).toEqual({ count: 2, best: 2, today: false });
    expect(await loadStreak(store, 't2_alice', start + 3 * day)).toEqual({ count: 0, best: 2, today: false });
    expect((await recordStreakDay(store, 't2_alice', start + 3 * day)).streak).toEqual({ count: 1, best: 2, today: true });
  });
});
