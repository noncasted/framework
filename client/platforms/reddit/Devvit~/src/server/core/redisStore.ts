import { redis } from '@devvit/web/server';
import type { HashWrite, Store } from './store';

// The Store over the Redis of Devvit. The read inside a transaction goes through the plain client: the TxClient of Devvit
// queues `get` without returning the value, and WATCH catches a write by anyone after it anyway.
export const redisStore: Store = {
  hGetAll: (key) => redis.hGetAll(key),

  async hSet(key, fields) {
    await redis.hSet(key, fields);
  },

  async hDel(key, fields) {
    if (fields.length > 0) await redis.hDel(key, fields);
  },

  async del(keys) {
    if (keys.length > 0) await redis.del(...keys);
  },

  async expire(key, seconds) {
    await redis.expire(key, seconds);
  },

  async transact(key, decide) {
    const tx = await redis.watch(key);
    let write: HashWrite;

    try {
      write = decide(await redis.hGetAll(key));
    } catch (error) {
      await tx.unwatch();
      throw error;
    }

    await tx.multi();
    let queued = 0;

    if (write.kind === 'delete') {
      await tx.del(key);
      queued++;
    } else {
      if (Object.keys(write.fields).length > 0) {
        await tx.hSet(key, write.fields);
        queued++;
      }

      if (write.deleteFields && write.deleteFields.length > 0) {
        await tx.hDel(key, write.deleteFields);
        queued++;
      }

      if (write.ttlSeconds !== undefined) {
        await tx.expire(key, write.ttlSeconds);
        queued++;
      }
    }

    // An empty EXEC could not be told from a conflict.
    if (queued === 0) throw new Error(`${key}: a transaction that writes nothing`);

    // A WATCH conflict comes back as an empty result (nil of EXEC).
    const result = await tx.exec();
    return result.length === queued;
  },

  zScore: (key, member) => redis.zScore(key, member),

  async zAdd(key, member, score) {
    await redis.zAdd(key, { member, score });
  },

  zIncrBy: (key, member, delta) => redis.zIncrBy(key, member, delta),

  async zRem(key, members) {
    if (members.length > 0) await redis.zRem(key, members);
  },

  zCard: (key) => redis.zCard(key),

  zRank: (key, member) => redis.zRank(key, member),

  zRangeByScore: (key, min, max, count) => redis.zRange(key, min, max, { by: 'score', limit: { offset: 0, count } }),

  zRangeByRank: (key, start, stop, reverse) => redis.zRange(key, start, stop, { by: 'rank', reverse }),

  async zRemRangeByRank(key, start, stop) {
    await redis.zRemRangeByRank(key, start, stop);
  },

  async zCountBelow(key, score, maxScore) {
    // The first member with a score >= `score`: its rank is the number of members below it, whatever the order of ties.
    const [first] = await redis.zRange(key, score, maxScore, { by: 'score', limit: { offset: 0, count: 1 } });

    if (!first) return redis.zCard(key);

    const rank = await redis.zRank(key, first.member);

    if (rank === undefined) throw new Error(`${key}: ${first.member} left the set during the count`);

    return rank;
  },
};
