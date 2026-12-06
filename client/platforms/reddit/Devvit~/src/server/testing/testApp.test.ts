import { describe, expect, it } from 'vitest';
import { TestApp } from './testApp';
import { TestDeps } from './testDeps';

describe('TestApp', () => {
  it('answers a request of the platform and of the game through fetch', async () => {
    const app = new TestApp(new TestDeps(), (routes) => routes.get('/api/game/ping', (c) => c.json({ pong: true })));

    const user = await app.fetch(new Request('http://stand/api/platform/user'));
    const ping = await app.fetch(new Request('http://stand/api/game/ping'));

    expect(await user.json()).toMatchObject({ loggedIn: true, name: 'alice' });
    expect(await ping.json()).toEqual({ pong: true });
  });
});
