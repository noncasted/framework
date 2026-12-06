import type { Hono } from 'hono';
import { emptyBodyLimit, limitBody } from '../core/bodyLimit';
import { HttpError } from '../core/httpError';
import { lastJourney } from '../core/journeys';
import { parseJsonObject, rejectUnknownFields } from '../core/json';
import type { PlatformDeps } from '../core/platformDeps';

// The subscription to the subreddit of the game. Reddit has no API to check one, so the server remembers its own: hash
// `social:{userId}`, `subscribed` = '1'. GET /api/platform/social -> { loggedIn, subscribed }; POST /api/platform/subscribe
// {} -> { subscribed: true } (logged out 401, a refusal of Reddit 502), a Journeys interaction in the last journey.

export const socialKey = (userId: string): string => `social:${userId}`;

export function addSocialRoutes(routes: Hono, deps: PlatformDeps): void {
  routes.get('/social', async (c) => {
    const userId = deps.maybeUserId();

    if (!userId) return c.json({ loggedIn: false, subscribed: false });

    return c.json({ loggedIn: true, subscribed: (await deps.store.hGetAll(socialKey(userId))).subscribed === '1' });
  });

  routes.post('/subscribe', limitBody(emptyBodyLimit), async (c) => {
    const userId = deps.userId();
    rejectUnknownFields(parseJsonObject(await c.req.text()), [], '');

    try {
      await deps.social.subscribe();
    } catch (error) {
      console.error('[Social] subscribe refused', error);
      throw new HttpError(502, 'Reddit refused the subscription');
    }

    await deps.store.hSet(socialKey(userId), { subscribed: '1' });

    const journeyId = await lastJourney(deps.store, userId);

    if (journeyId) await deps.journeys.interaction(journeyId, 'subscribe', 'subreddit');

    return c.json({ subscribed: true });
  });
}
