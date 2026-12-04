import { context } from '@devvit/web/server';
import { HttpError } from './httpError';

// The id of the Reddit user of the request (t2_...) from the context of Devvit, never from the body: /api/* are public.
// A logged out viewer has none: 401.
export function requestUserId(): string {
  const id = context.userId;

  if (!id) throw new HttpError(401, 'no logged in Reddit user');

  return id;
}
