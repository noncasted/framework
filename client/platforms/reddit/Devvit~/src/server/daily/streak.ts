import { dayNumber } from '../core/gameDay';
import type { HashFields, Store } from '../core/store';
import { transactIfChanged } from '../core/transactRetry';

// The daily streak of a player: UTC days in a row with at least one finished run of the day. Hash `streak:{userId}`: `day`
// (the day number of the last counted run, core/gameDay), `count`, `best`. The first run of a day after a day with one adds
// 1, after a missed day starts again at 1.

export const streakKey = (userId: string): string => `streak:${userId}`;

export type Streak = {
  // As it stands now: 0 once a day is missed.
  count: number;
  best: number;
  // A run of today is counted.
  today: boolean;
};

export function parseStreak(fields: HashFields, now: number): Streak {
  const today = dayNumber(now);
  const day = Number(fields.day ?? '-2');
  const stored = Number(fields.count ?? '0');

  return { count: day >= today - 1 ? stored : 0, best: Number(fields.best ?? '0'), today: day === today };
}

export async function loadStreak(store: Store, userId: string, now: number): Promise<Streak> {
  return parseStreak(await store.hGetAll(streakKey(userId)), now);
}

// A finished run of the day at `now`. The streak after it; `counted`: the run was the first of its UTC day.
export async function recordStreakDay(store: Store, userId: string, now: number): Promise<{ streak: Streak; counted: boolean }> {
  let streak: Streak | undefined;
  let counted = false;

  await transactIfChanged(store, streakKey(userId), (fields) => {
    const current = parseStreak(fields, now);
    counted = !current.today;
    streak = counted ? { count: current.count + 1, best: Math.max(current.best, current.count + 1), today: true } : current;

    if (!counted) return undefined;

    return { kind: 'set', fields: { day: String(dayNumber(now)), count: String(streak.count), best: String(streak.best) } };
  });

  return { streak: streak!, counted };
}
