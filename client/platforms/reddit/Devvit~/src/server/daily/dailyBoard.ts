import { readProfiles } from '../core/profiles';
import type { Store } from '../core/store';

// The board of a UTC day of a daily game: sorted set `daily:{yyyymmdd}`, member the user id, score the best result of the
// player that day (an integer, higher is better; the game encodes its result into it). A day is kept for a month.

export const dailyBoardKey = (day: number): string => `daily:${day}`;

export const dailyBoardDays = 30;
const dailyBoardTtlSeconds = dailyBoardDays * 24 * 3600;

const maxScore = Number.MAX_SAFE_INTEGER;

export type DailyStanding = {
  // 1 + the players of the day with a better score.
  place: number;
  players: number;
};

export type DailyEntry = { userId: string; name: string; score: number };

function checkScore(score: number): void {
  if (!Number.isSafeInteger(score) || score < 0) throw new Error(`A score of a daily board must be a whole number >= 0: ${score}`);
}

// Keeps the better of the stored score of the player and `score` (Redis of Devvit has no ZADD GT: a read, then a write; only
// two results of the same player at once could race, and the lower one would have to land last). The best after it.
export async function submitBest(store: Store, day: number, userId: string, score: number): Promise<{ best: number; improved: boolean }> {
  checkScore(score);
  const key = dailyBoardKey(day);
  const stored = await store.zScore(key, userId);

  if (stored !== undefined && stored >= score) return { best: stored, improved: false };

  await store.zAdd(key, userId, score);
  await store.expire(key, dailyBoardTtlSeconds);
  return { best: score, improved: true };
}

// Where `score` stands among the players of the day.
export async function standing(store: Store, day: number, score: number): Promise<DailyStanding> {
  checkScore(score);
  const key = dailyBoardKey(day);
  const [players, notAbove] = await Promise.all([store.zCard(key), store.zCountBelow(key, score + 1, maxScore)]);

  return { place: 1 + players - notAbove, players };
}

// The best `count` players of the day with their names (profiles of core/profiles; the id without one).
export async function top(store: Store, day: number, count: number): Promise<DailyEntry[]> {
  const entries = await store.zRangeByRank(dailyBoardKey(day), 0, count - 1, true);
  const profiles = await readProfiles(store, entries.map((entry) => entry.member));

  return entries.map((entry, index) => ({ userId: entry.member, name: profiles[index]!.name, score: entry.score }));
}

// The players of a day and the best score (undefined: nobody played), for the sticky of the next day.
export async function boardSummary(store: Store, day: number): Promise<{ players: number; best: number | undefined }> {
  const [players, [leader]] = await Promise.all([store.zCard(dailyBoardKey(day)), store.zRangeByRank(dailyBoardKey(day), 0, 0, true)]);

  return { players, best: leader?.score };
}
