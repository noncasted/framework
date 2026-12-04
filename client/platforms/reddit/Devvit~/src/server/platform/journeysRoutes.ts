import type { Hono } from 'hono';
import { emptyBodyLimit, limitBody } from '../core/bodyLimit';
import type { PlatformDeps } from '../core/platformDeps';

// POST /api/platform/journeys/app-ready: Journeys App.Ready, sent by the game once it takes input (RedditMoments of the
// platform reddit, the moment Loaded). A viewer of the feed counts too: no user is needed.
export function addJourneysRoutes(routes: Hono, deps: PlatformDeps): void {
  routes.post('/journeys/app-ready', limitBody(emptyBodyLimit), async (c) => {
    await deps.journeys.appReady();
    return c.json({ ok: true });
  });
}
