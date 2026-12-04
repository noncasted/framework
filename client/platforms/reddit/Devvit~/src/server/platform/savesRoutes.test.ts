import { describe, expect, it } from 'vitest';
import { TestApp } from '../testing/testApp';
import { TestDeps } from '../testing/testDeps';
import { saveKey, savesLimitBytes } from './savesRoutes';

const path = '/api/platform/saves';

describe('/api/platform/saves', () => {
  it('is empty at first, then gives back what was saved', async () => {
    const app = new TestApp(new TestDeps());

    expect(await app.call('GET', path)).toEqual({ status: 200, json: { json: '' } });
    expect(await app.call('POST', path, { json: '{"a":1}' })).toEqual({ status: 200, json: { ok: true } });
    expect(await app.call('GET', path)).toEqual({ status: 200, json: { json: '{"a":1}' } });
  });

  it('keeps the saves of each user apart', async () => {
    const app = new TestApp(new TestDeps());
    await app.call('POST', path, { json: 'alice' });
    app.deps.signIn('t2_bob');

    expect((await app.call('GET', path)).json).toEqual({ json: '' });
  });

  it('clears the save with an empty json', async () => {
    const app = new TestApp(new TestDeps());
    await app.call('POST', path, { json: '{"a":1}' });

    expect((await app.call('POST', path, { json: '' })).status).toBe(200);
    expect(app.deps.store.hasHash(saveKey('t2_alice'))).toBe(false);
    expect((await app.call('GET', path)).json).toEqual({ json: '' });
  });

  it('refuses a save above the limit of the UTF-8 bytes with 413, the stored one stays', async () => {
    const app = new TestApp(new TestDeps());
    await app.call('POST', path, { json: 'kept' });
    const twoBytes = 'é'.repeat(savesLimitBytes / 2);

    expect((await app.call('POST', path, { json: twoBytes })).status).toBe(200);
    expect((await app.call('POST', path, { json: `${twoBytes}x` })).status).toBe(413);
    expect((await app.call('GET', path)).json).toEqual({ json: twoBytes });
  });

  it('refuses a logged out viewer with 401', async () => {
    const app = new TestApp(new TestDeps());
    app.deps.signOut();

    expect((await app.call('GET', path)).status).toBe(401);
    expect((await app.call('POST', path, { json: '{}' })).status).toBe(401);
  });

  it('refuses a body of another shape with 400', async () => {
    const app = new TestApp(new TestDeps());

    expect((await app.call('POST', path, { json: 1 })).status).toBe(400);
    expect((await app.call('POST', path, { json: '', more: 1 })).status).toBe(400);
    expect((await app.call('POST', path, 'not json')).status).toBe(400);
  });
});
