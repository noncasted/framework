import type { Hono } from 'hono';
import type { PlatformDeps } from '../core/platformDeps';
import { touchOwnProfile } from '../core/profiles';

// GET /api/platform/user -> { loggedIn, name } (RedditUserBody of the platform reddit; name '' logged out). The game reads it
// once at its start, so it also refreshes the profile the boards show.
export function addUserRoutes(routes: Hono, deps: PlatformDeps): void {
  routes.get('/user', async (c) => {
    const userId = deps.maybeUserId();

    if (!userId) return c.json({ loggedIn: false, name: '' });

    return c.json({ loggedIn: true, name: await touchOwnProfile(deps, userId) });
  });
}
