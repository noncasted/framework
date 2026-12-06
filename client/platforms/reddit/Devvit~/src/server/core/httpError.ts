import type { Context } from 'hono';
import type { ContentfulStatusCode } from 'hono/utils/http-status';

// An answer of a route other than 200: thrown by the logic, turned into a JSON response by `errorResponse` (onError of the
// routes). `body` always has `error`; a conflict adds the current state the client must take.
export class HttpError extends Error {
  readonly status: ContentfulStatusCode;
  readonly body: Record<string, unknown>;

  constructor(status: ContentfulStatusCode, error: string, extra: Record<string, unknown> = {}) {
    super(`${status} ${error}`);
    this.status = status;
    this.body = { error, ...extra };
  }
}

export function badRequest(error: string): HttpError {
  return new HttpError(400, error);
}

// onError of the routes: an HttpError is the answer, anything else is a bug of the server (500 of Hono).
export function errorResponse(error: Error, c: Context): Response {
  if (error instanceof HttpError) return c.json(error.body, error.status);

  console.error('[Api] unexpected error', error);
  return c.json({ error: 'internal' }, 500);
}
