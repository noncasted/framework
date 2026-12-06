import { context } from '@devvit/web/server';
import { unixNow } from './clock';
import { devvitJourneys } from './journeys';
import type { PlatformDeps } from './platformDeps';
import { devvitUsers } from './redditUsers';
import { redisStore } from './redisStore';
import { requestUserId } from './requestUser';
import { devvitSocial } from './social';

// The platform of a request of the Devvit server: Redis, the user of the context, the clock, the Reddit API.
export const devvitDeps: PlatformDeps = {
  store: redisStore,
  userId: requestUserId,
  maybeUserId: () => context.userId,
  now: unixNow,
  users: devvitUsers,
  journeys: devvitJourneys,
  social: devvitSocial,
};
