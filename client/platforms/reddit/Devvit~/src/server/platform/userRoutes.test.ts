import { describe, expect, it } from 'vitest';
import { profileKey } from '../core/profiles';
import { TestApp } from '../testing/testApp';
import { TestDeps } from '../testing/testDeps';

describe('GET /api/platform/user', () => {
  it('gives the name of a logged in user and writes his profile', async () => {
    const app = new TestApp(new TestDeps());

    expect(await app.call('GET', '/api/platform/user')).toEqual({ status: 200, json: { loggedIn: true, name: 'alice' } });
    expect(await app.deps.store.hGetAll(profileKey('t2_alice'))).toMatchObject({ name: 'alice' });
  });

  it('answers a logged out viewer without a name', async () => {
    const app = new TestApp(new TestDeps());
    app.deps.signOut();

    expect(await app.call('GET', '/api/platform/user')).toEqual({ status: 200, json: { loggedIn: false, name: '' } });
  });
});
