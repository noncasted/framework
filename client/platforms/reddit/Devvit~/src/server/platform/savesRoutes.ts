import type { Hono } from 'hono';
import { limitBody } from '../core/bodyLimit';
import { HttpError } from '../core/httpError';
import { parseJsonObject, readString, rejectUnknownFields } from '../core/json';
import type { PlatformDeps } from '../core/platformDeps';

// The saves of a logged in player: one JSON text of the game (RedditSaves of the platform reddit) in hash `save:{userId}`,
// field `json`. GET -> { json } ('' for none); POST { json } -> { ok }, an empty `json` clears the save (after a broken
// one). Logged out: 401.

export const saveKey = (userId: string): string => `save:${userId}`;

// RedditSaves.LimitBytes: the UTF-8 bytes of the value of `json`.
export const savesLimitBytes = 256 * 1024;

// The body is the value escaped into JSON: every byte of it may take up to 6 characters (\u0000).
const savesBodyLimit = savesLimitBytes * 6 + 1024;

const anything = /^[\s\S]*$/;

export function addSavesRoutes(routes: Hono, deps: PlatformDeps): void {
  routes.get('/saves', async (c) => {
    const userId = deps.userId();
    return c.json({ json: (await deps.store.hGetAll(saveKey(userId))).json ?? '' });
  });

  routes.post('/saves', limitBody(savesBodyLimit), async (c) => {
    const userId = deps.userId();
    const body = parseJsonObject(await c.req.text());
    rejectUnknownFields(body, ['json'], '');
    const json = readString(body, 'json', anything);
    const size = Buffer.byteLength(json, 'utf8');

    if (size > savesLimitBytes) throw new HttpError(413, `the save takes ${size} bytes, at most ${savesLimitBytes}`);

    if (json === '') await deps.store.del([saveKey(userId)]);
    else await deps.store.hSet(saveKey(userId), { json });

    return c.json({ ok: true });
  });
}
