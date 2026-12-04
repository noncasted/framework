import { Hono } from 'hono';
import { errorResponse } from '../core/httpError';
import type { PlatformDeps } from '../core/platformDeps';
import { addJourneysRoutes } from './journeysRoutes';
import { addSavesRoutes } from './savesRoutes';
import { addSocialRoutes } from './socialRoutes';
import { addUserRoutes } from './userRoutes';

// The routes every game on Reddit has, mounted by the game at /api/platform (the paths RedditPaths of the platform reddit
// calls): user, saves, journeys/app-ready, social, subscribe.
export function platformRoutes(deps: PlatformDeps): Hono {
  const routes = new Hono();
  routes.onError(errorResponse);
  addUserRoutes(routes, deps);
  addSavesRoutes(routes, deps);
  addJourneysRoutes(routes, deps);
  addSocialRoutes(routes, deps);
  return routes;
}
