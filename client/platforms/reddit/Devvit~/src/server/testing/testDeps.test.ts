import { describe, expect, it } from 'vitest';
import { TestDeps } from './testDeps';

describe('TestDeps Reddit fakes', () => {
  it('removes a flair and logs it', async () => {
    const deps = new TestDeps();
    await deps.social.setFlair('bob', 'day 3', { backgroundColor: '#000000', textColor: 'light' });
    await deps.social.removeFlair('bob');

    expect(deps.flairs.has('bob')).toBe(false);
    expect(deps.redditLog.at(-1)).toBe('unflair bob');
  });

  it('names the subreddit', () => {
    expect(new TestDeps().social.subredditName()).toBe('kit_test');
  });

  it('finds a user by an id or a name, none for `nobody`', async () => {
    const { users } = new TestDeps();

    expect(await users.find('t2_bob')).toEqual({ userId: 't2_bob', name: 'bob' });
    expect(await users.find('bob')).toEqual({ userId: 't2_bob', name: 'bob' });
    expect(await users.find('nobody')).toBeUndefined();
  });
});
