import type { HashFields, HashWrite, ScoredMember, Store } from '../core/store';

// The Store in memory for the tests, with the semantics of the Redis of Devvit the logic relies on: an absent hash reads
// as {}, HSET merges fields, a transaction fails when the key changed after its read, sorted sets order ties by member.
export class MemoryStore implements Store {
  private readonly hashes = new Map<string, HashFields>();
  private readonly sets = new Map<string, Map<string, number>>();
  private readonly versions = new Map<string, number>();
  private beforeCommit: (() => void) | undefined;

  // Runs `write` once, inside the next transaction, between its read and its commit: a concurrent request.
  interleaveOnce(write: () => void): void {
    this.beforeCommit = write;
  }

  hasHash(key: string): boolean {
    return this.hashes.has(key);
  }

  async hGetAll(key: string): Promise<HashFields> {
    return { ...(this.hashes.get(key) ?? {}) };
  }

  async hSet(key: string, fields: HashFields): Promise<void> {
    this.writeHash(key, fields);
  }

  async hDel(key: string, fields: string[]): Promise<void> {
    this.deleteFields(key, fields);
  }

  async del(keys: string[]): Promise<void> {
    for (const key of keys) {
      this.hashes.delete(key);
      this.sets.delete(key);
      this.touch(key);
    }
  }

  // The time to live of every key that has one; the store of a test never expires them.
  readonly ttls = new Map<string, number>();

  async expire(key: string, seconds: number): Promise<void> {
    this.ttls.set(key, seconds);
  }

  // Every key of any type: the test of the deletion of a player looks for his id in all of them.
  keys(): string[] {
    return [...this.hashes.keys(), ...this.sets.keys()];
  }

  // The fields or members and values of a key, as text.
  dump(key: string): string {
    return JSON.stringify(this.hashes.get(key) ?? [...(this.sets.get(key) ?? new Map<string, number>())]);
  }

  async transact(key: string, decide: (current: HashFields) => HashWrite): Promise<boolean> {
    const version = this.versions.get(key) ?? 0;
    const write = decide(await this.hGetAll(key));
    const interleaved = this.beforeCommit;
    this.beforeCommit = undefined;
    interleaved?.();

    if ((this.versions.get(key) ?? 0) !== version) return false;

    if (write.kind === 'delete') {
      this.hashes.delete(key);
      this.touch(key);
    } else {
      this.writeHash(key, write.fields);
      this.deleteFields(key, write.deleteFields ?? []);
    }

    return true;
  }

  // A write of another request, outside of any transaction: HSET.
  writeHash(key: string, fields: HashFields): void {
    this.hashes.set(key, { ...(this.hashes.get(key) ?? {}), ...fields });
    this.touch(key);
  }

  async zScore(key: string, member: string): Promise<number | undefined> {
    return this.sets.get(key)?.get(member);
  }

  async zAdd(key: string, member: string, score: number): Promise<void> {
    const set = this.sets.get(key) ?? new Map<string, number>();
    set.set(member, score);
    this.sets.set(key, set);
  }

  async zIncrBy(key: string, member: string, delta: number): Promise<number> {
    const score = ((await this.zScore(key, member)) ?? 0) + delta;
    await this.zAdd(key, member, score);
    return score;
  }

  async zRem(key: string, members: string[]): Promise<void> {
    for (const member of members) this.sets.get(key)?.delete(member);
  }

  async zCard(key: string): Promise<number> {
    return this.sets.get(key)?.size ?? 0;
  }

  async zRank(key: string, member: string): Promise<number | undefined> {
    const index = this.sorted(key).findIndex((entry) => entry.member === member);
    return index < 0 ? undefined : index;
  }

  async zRangeByScore(key: string, min: number, max: number, count: number): Promise<ScoredMember[]> {
    return this.sorted(key)
      .filter((entry) => entry.score >= min && entry.score <= max)
      .slice(0, count);
  }

  async zRangeByRank(key: string, start: number, stop: number, reverse: boolean): Promise<ScoredMember[]> {
    const sorted = this.sorted(key);

    if (reverse) sorted.reverse();

    const last = stop < 0 ? sorted.length + stop : stop;
    return last < start ? [] : sorted.slice(start, last + 1);
  }

  async zRemRangeByRank(key: string, start: number, stop: number): Promise<void> {
    const removed = await this.zRangeByRank(key, start, stop, false);
    await this.zRem(
      key,
      removed.map((entry) => entry.member)
    );
  }

  async zCountBelow(key: string, score: number): Promise<number> {
    return [...(this.sets.get(key)?.values() ?? [])].filter((value) => value < score).length;
  }

  private sorted(key: string): ScoredMember[] {
    return [...(this.sets.get(key) ?? new Map<string, number>())]
      .map(([member, score]) => ({ member, score }))
      .sort((a, b) => a.score - b.score || (a.member < b.member ? -1 : a.member > b.member ? 1 : 0));
  }

  private deleteFields(key: string, fields: string[]): void {
    const hash = this.hashes.get(key);

    if (!hash) return;

    for (const field of fields) delete hash[field];

    if (Object.keys(hash).length === 0) this.hashes.delete(key);

    this.touch(key);
  }

  private touch(key: string): void {
    this.versions.set(key, (this.versions.get(key) ?? 0) + 1);
  }
}
