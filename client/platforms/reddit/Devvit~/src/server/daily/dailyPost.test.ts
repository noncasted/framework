import { describe, expect, it } from 'vitest';
import { TestDeps } from '../testing/testDeps';
import { dailyPostKey, ensureDailyPost } from './dailyPost';
import { ensureSticky, stickyKey } from './sticky';

const texts = async (day: number) => ({ title: `Run of ${day}`, sticky: `Results of ${day}` });

function deps(): TestDeps {
  const deps = new TestDeps();
  deps.setTime('2026-12-05T00:05:00Z');
  deps.signOut();
  return deps;
}

describe('the post of the day', () => {
  it('is made once per day with its sticky, a new one the next day', async () => {
    const d = deps();

    expect(await ensureDailyPost(d, texts)).toEqual({ postId: 't3_p1', made: true });
    expect(await ensureDailyPost(d, texts)).toEqual({ postId: 't3_p1', made: false });
    d.advance(24 * 3600);
    expect(await ensureDailyPost(d, texts)).toEqual({ postId: 't3_p2', made: true });
    expect(d.redditLog).toEqual([
      'post t3_p1 Run of 20261205',
      'sticky t3_p1 Results of 20261205',
      'post t3_p2 Run of 20261206',
      'sticky t3_p2 Results of 20261206',
    ]);
  });

  it('is made by one of two requests at once, the lock of a dead request is taken again', async () => {
    const d = deps();
    d.store.interleaveOnce(() => d.store.writeHash(dailyPostKey(20261205), { lock: String(d.now()) }));

    expect(await ensureDailyPost(d, texts)).toBeUndefined();
    expect(d.redditLog).toEqual([]);

    d.advance(121);
    expect(await ensureDailyPost(d, texts)).toEqual({ postId: 't3_p1', made: true });
  });
});

describe('the sticky of a post', () => {
  it('is made once', async () => {
    const d = deps();

    expect(await ensureSticky(d, 't3_old', 'text')).toBe('t1_c1');
    expect(await ensureSticky(d, 't3_old', 'text')).toBe('t1_c1');
    expect(d.redditLog).toEqual(['sticky t3_old text']);
  });

  it('answers 409 while another request makes it', async () => {
    const d = deps();
    d.store.writeHash(stickyKey('t3_old'), { lock: String(d.now()) });

    await expect(ensureSticky(d, 't3_old', 'text')).rejects.toMatchObject({ status: 409 });
  });
});
