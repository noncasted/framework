import type { Journeys } from './journeys';
import type { RedditUsers } from './redditUsers';
import type { Social } from './social';
import type { Store } from './store';

// What the routes of the kit take from the platform: the store, the user of the request, the time, the users of Reddit,
// the Journeys and the social actions of Reddit. `devvitDeps` is the real one, `TestDeps` of testing/ the fake. A game
// extends the type with its own (`type GameDeps = PlatformDeps & { newRunId(): string }`).
export type PlatformDeps = {
  store: Store;
  // The user of the request; 401 without one.
  userId(): string;
  // The user of the request, undefined for a logged out viewer (the routes that answer him too).
  maybeUserId(): string | undefined;
  now(): number;
  users: RedditUsers;
  journeys: Journeys;
  social: Social;
};
