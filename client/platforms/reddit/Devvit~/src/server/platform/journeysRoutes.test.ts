import { describe, expect, it } from 'vitest';
import { TestApp } from '../testing/testApp';
import { TestDeps } from '../testing/testDeps';

describe('POST /api/platform/journeys/app-ready', () => {
  it('sends App.Ready, for a logged out viewer too', async () => {
    const app = new TestApp(new TestDeps());
    app.deps.signOut();

    expect(await app.call('POST', '/api/platform/journeys/app-ready', {})).toEqual({ status: 200, json: { ok: true } });
    expect(app.deps.journeyLog).toEqual(['app-ready']);
  });
});
