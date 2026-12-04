import { describe, expect, it } from 'vitest';
import { TestDeps } from '../testing/testDeps';
import { refreshFlair } from './flair';

const style = { backgroundColor: '#101020', textColor: 'light' } as const;

describe('the flair', () => {
  it('is written only when its text changes', async () => {
    const deps = new TestDeps();
    await refreshFlair(deps, 't2_alice', 'Best 1:00 | Streak 1', style);
    await refreshFlair(deps, 't2_alice', 'Best 1:00 | Streak 1', style);
    await refreshFlair(deps, 't2_alice', 'Best 1:20 | Streak 1', style);

    expect(deps.redditLog).toEqual([
      'flair alice Best 1:00 | Streak 1 (#101020 light)',
      'flair alice Best 1:20 | Streak 1 (#101020 light)',
    ]);
  });

  it('is tried again by the next call after a refusal of Reddit', async () => {
    const deps = new TestDeps();
    deps.flairRefused = true;
    await refreshFlair(deps, 't2_alice', 'Best 1:00 | Streak 1', style);
    deps.flairRefused = false;
    await refreshFlair(deps, 't2_alice', 'Best 1:00 | Streak 1', style);

    expect(deps.flairs.get('alice')).toBe('Best 1:00 | Streak 1');
  });
});
