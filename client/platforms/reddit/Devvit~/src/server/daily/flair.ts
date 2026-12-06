import type { PlatformDeps } from '../core/platformDeps';
import { touchOwnProfile } from '../core/profiles';
import type { FlairStyle } from '../core/social';

// The user flair of a player in the subreddit of the game, its text written by the game (plain text, no emoji). Written
// only when the text changes (the rate limits of the Reddit API) and remembered in hash `flair:{userId}` (`text`); a
// refusal of Reddit (the app is no moderator, user flair is off) is retried by the next call.

export const flairKey = (userId: string): string => `flair:${userId}`;

// After an accepted result: a failure of Reddit here never loses the answer of the result.
export async function refreshFlair(deps: PlatformDeps, userId: string, text: string, style: FlairStyle): Promise<void> {
  if ((await deps.store.hGetAll(flairKey(userId))).text === text) return;

  let name: string;

  try {
    name = await touchOwnProfile(deps, userId);
  } catch (error) {
    console.error(`[Flair] no name of ${userId}`, error);
    return;
  }

  if (await deps.social.setFlair(name, text, style)) await deps.store.hSet(flairKey(userId), { text });
}
