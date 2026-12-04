import type { PlatformDeps } from './platformDeps';
import type { RedditUser } from './redditUsers';
import type { Store } from './store';

// The names and snoovatars of the players a game shows to others (a board of a day): hash `u:{userId}` (`name`, `avatar`,
// `at`), written from the Reddit API by GET /api/platform/user (every start of the game). A list then reads the store, not
// the Reddit API once per row.

export const profileKey = (userId: string): string => `u:${userId}`;

// A name of a day ago is taken from Reddit again (a new snoovatar, a renamed account).
const profileMaxAgeSeconds = 24 * 3600;

export type Profile = {
  name: string;
  avatar: string | null;
};

export async function saveProfile(store: Store, user: RedditUser, now: number): Promise<void> {
  await store.hSet(profileKey(user.userId), { name: user.name, avatar: user.avatar ?? '', at: String(now) });
}

// The name of the user of the request, refreshed from Reddit when absent or old.
export async function touchOwnProfile(deps: PlatformDeps, userId: string): Promise<string> {
  const now = deps.now();
  const stored = await deps.store.hGetAll(profileKey(userId));

  if (stored.name !== undefined && now - Number(stored.at) < profileMaxAgeSeconds) return stored.name;

  const user = await deps.users.current(userId);
  await saveProfile(deps.store, user, now);
  return user.name;
}

// A player whose profile was never written shows as his id.
export async function readProfiles(store: Store, userIds: readonly string[]): Promise<Profile[]> {
  const records = await Promise.all(userIds.map((userId) => store.hGetAll(profileKey(userId))));

  return records.map((fields, index) => ({
    name: fields.name ?? userIds[index]!,
    avatar: fields.avatar ? fields.avatar : null,
  }));
}
