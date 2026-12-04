import { describe, expect, it } from 'vitest';
import { rememberJourney } from '../core/journeys';
import { TestApp } from '../testing/testApp';
import { TestDeps } from '../testing/testDeps';

describe('/api/platform/social and /subscribe', () => {
  it('remembers the subscription and tells it in the journey of the last run', async () => {
    const app = new TestApp(new TestDeps());
    await rememberJourney(app.deps.store, 't2_alice', 'j7');

    expect((await app.call('GET', '/api/platform/social')).json).toEqual({ loggedIn: true, subscribed: false });
    expect(await app.call('POST', '/api/platform/subscribe', {})).toEqual({ status: 200, json: { subscribed: true } });
    expect((await app.call('GET', '/api/platform/social')).json).toEqual({ loggedIn: true, subscribed: true });
    expect(app.deps.redditLog).toEqual(['subscribe t2_alice']);
    expect(app.deps.journeyLog).toEqual(['interaction j7 subscribe subreddit']);
  });

  it('answers 502 when Reddit refuses, nothing is remembered', async () => {
    const app = new TestApp(new TestDeps());
    app.deps.subscribeRefused = true;

    expect((await app.call('POST', '/api/platform/subscribe', {})).status).toBe(502);
    expect((await app.call('GET', '/api/platform/social')).json).toEqual({ loggedIn: true, subscribed: false });
  });

  it('shows a logged out viewer as not subscribed and refuses his subscribe with 401', async () => {
    const app = new TestApp(new TestDeps());
    app.deps.signOut();

    expect((await app.call('GET', '/api/platform/social')).json).toEqual({ loggedIn: false, subscribed: false });
    expect((await app.call('POST', '/api/platform/subscribe', {})).status).toBe(401);
  });
});
