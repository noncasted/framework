// The part of the Redis of Devvit the server uses, behind a type so the logic runs on a fake in memory in the tests
// (`redisStore` is the real one, `MemoryStore` of testing/ the fake). Hashes hold the records of a player, sorted sets the boards.

export type HashFields = Record<string, string>;

// What a transaction writes into its hash: fields set over the current ones (HSET, with a time to live) and fields
// removed (HDEL), or a delete of the key.
export type HashWrite =
  | { kind: 'set'; fields: HashFields; deleteFields?: string[]; ttlSeconds?: number }
  | { kind: 'delete' };

export type ScoredMember = {
  member: string;
  score: number;
};

export type Store = {
  // An empty record when the key is absent.
  hGetAll(key: string): Promise<HashFields>;
  hSet(key: string, fields: HashFields): Promise<void>;
  hDel(key: string, fields: string[]): Promise<void>;
  // Removes the keys of any type (the deletion of the data of a player).
  del(keys: string[]): Promise<void>;
  // A time to live of a key of any type (a board of a day).
  expire(key: string, seconds: number): Promise<void>;

  // Optimistic transaction over one hash: WATCH, read, `decide`, MULTI, write, EXEC. `decide` throws to refuse (nothing is
  // written). False when another request changed the key between the read and the write.
  transact(key: string, decide: (current: HashFields) => HashWrite): Promise<boolean>;

  zScore(key: string, member: string): Promise<number | undefined>;
  zAdd(key: string, member: string, score: number): Promise<void>;
  // The new score.
  zIncrBy(key: string, member: string, delta: number): Promise<number>;
  zRem(key: string, members: string[]): Promise<void>;
  zCard(key: string): Promise<number>;
  // The rank from the lowest score (0), undefined for a stranger.
  zRank(key: string, member: string): Promise<number | undefined>;
  // Members with `min <= score <= max`, lowest first, at most `count`.
  zRangeByScore(key: string, min: number, max: number, count: number): Promise<ScoredMember[]>;
  // Members of ranks `start..stop` (inclusive, -1 the last), lowest first or highest first (`reverse`).
  zRangeByRank(key: string, start: number, stop: number, reverse: boolean): Promise<ScoredMember[]>;
  // Removes the members of ranks `start..stop` from the lowest.
  zRemRangeByRank(key: string, start: number, stop: number): Promise<void>;

  // The number of members with a score strictly below `score` (exact with ties, unlike the rank of a member).
  zCountBelow(key: string, score: number, maxScore: number): Promise<number>;
};
