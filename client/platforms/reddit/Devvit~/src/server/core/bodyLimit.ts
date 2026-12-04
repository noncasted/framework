import type { MiddlewareHandler } from 'hono';
import { bodyLimit } from 'hono/body-limit';
import { HttpError } from './httpError';

// A body above `maxSize` bytes is refused with 413 before it is read.
export function limitBody(maxSize: number): MiddlewareHandler {
  return bodyLimit({
    maxSize,
    onError: () => {
      throw new HttpError(413, `body above ${maxSize} bytes`);
    },
  });
}

// The body of a request that carries nothing: `{}`.
export const emptyBodyLimit = 1024;
