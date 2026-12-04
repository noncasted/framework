import { HttpError } from '../core/httpError';
import type { PlatformDeps } from '../core/platformDeps';
import { transactIfChanged, transactRetry } from '../core/transactRetry';

// The one stickied comment of the app on a post of the game: the parent of the score comments of the players (the pattern
// Devvit requires). Hash `post:{postId}:sticky` (`commentId`); made with the post, or lazily by the first score comment of
// an older post. Two first comments at once: one takes `lock` and makes it, the other gets 409 (try again).

export const stickyKey = (postId: string): string => `post:${postId}:sticky`;

// A lock older than this is of a request that died: taken again.
const lockSeconds = 60;

// `text`: the text of the comment when it is made.
export async function ensureSticky(deps: PlatformDeps, postId: string, text: string): Promise<string> {
  const key = stickyKey(postId);
  const existing = (await deps.store.hGetAll(key)).commentId;

  if (existing) return existing;

  const now = deps.now();
  let made: string | undefined;
  const locked = await transactIfChanged(deps.store, key, (fields) => {
    made = fields.commentId;

    if (made || now - Number(fields.lock ?? '0') < lockSeconds) return undefined;

    return { kind: 'set', fields: { lock: String(now) } };
  });

  if (made) return made;
  if (!locked) throw new HttpError(409, 'the results comment is being made, try again');

  const commentId = await deps.social.createSticky(postId, text);
  await transactRetry(deps.store, key, () => ({ kind: 'set', fields: { commentId }, deleteFields: ['lock'] }));
  return commentId;
}
