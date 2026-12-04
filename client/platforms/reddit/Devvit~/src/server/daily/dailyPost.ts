import { utcDay } from '../core/clock';
import type { PlatformDeps } from '../core/platformDeps';
import { transactIfChanged, transactRetry } from '../core/transactRetry';
import { ensureSticky } from './sticky';

// The post of the day: every UTC day a new post of the game with the stickied comment of the app for the score comments of
// the day. Made by the scheduler of Devvit (a cron task of devvit.json), by the menu of a moderator or by the install
// trigger; one per day: hash `daily:post:{yyyymmdd}` (`postId`, `lock` while it is made). No user of the request: the
// scheduler has none.

export const dailyPostKey = (day: number): string => `daily:post:${day}`;

// The title of the post and the text of its sticky, written by the game for a yyyymmdd day (only once the post is made).
export type DailyPostTexts = (day: number) => Promise<{ title: string; sticky: string }>;

// A lock older than this is of a request that died: taken again.
const lockSeconds = 120;

// The post of today: made now, or the one made before. Undefined while another request is making it.
export async function ensureDailyPost(deps: PlatformDeps, texts: DailyPostTexts): Promise<{ postId: string; made: boolean } | undefined> {
  const now = deps.now();
  const day = utcDay(now);
  const key = dailyPostKey(day);
  let existing: string | undefined;

  const locked = await transactIfChanged(deps.store, key, (fields) => {
    existing = fields.postId;

    if (existing || now - Number(fields.lock ?? '0') < lockSeconds) return undefined;

    return { kind: 'set', fields: { lock: String(now) } };
  });

  if (existing) return { postId: existing, made: false };
  if (!locked) return undefined;

  const { title, sticky } = await texts(day);
  const postId = await deps.social.createPost(title);
  await transactRetry(deps.store, key, () => ({ kind: 'set', fields: { postId }, deleteFields: ['lock'] }));
  await ensureSticky(deps, postId, sticky);

  return { postId, made: true };
}
