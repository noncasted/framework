import { HttpError } from './httpError';
import type { HashFields, HashWrite, Store } from './store';

// A transaction over a hash several requests write at once (a lock, a record of a player): a conflict of WATCH reads the key
// again and decides again, a few times, before giving up with 409. `decide` must be pure (it runs once per try).
export const maxTries = 5;

export async function transactRetry(store: Store, key: string, decide: (current: HashFields) => HashWrite): Promise<void> {
  for (let attempt = 0; attempt < maxTries; attempt++) {
    if (await store.transact(key, decide)) return;
  }

  throw new HttpError(409, 'too many requests to the same record at once, try again');
}

class Unchanged extends Error {}

// transactRetry for a `decide` that may find nothing to write (the record is already as wanted): undefined. True when it
// wrote, false when there was nothing to write.
export async function transactIfChanged(
  store: Store,
  key: string,
  decide: (current: HashFields) => HashWrite | undefined
): Promise<boolean> {
  let written = true;

  try {
    await transactRetry(store, key, (fields) => {
      const write = decide(fields);

      if (!write) throw new Unchanged();

      return write;
    });
  } catch (error) {
    if (!(error instanceof Unchanged)) throw error;

    written = false;
  }

  return written;
}
