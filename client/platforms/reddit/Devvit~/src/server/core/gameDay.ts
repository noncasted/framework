// The days of a daily game: UTC days counted from the launch date of the game (day 1), the same number on the poster, the
// post of the day and the result of a run.

export const secondsPerDay = 24 * 3600;

// The UTC day as a number of days since 1970-01-01: consecutive days differ by 1.
export function dayNumber(unixSeconds: number): number {
  return Math.floor(unixSeconds / secondsPerDay);
}

// The UTC date of a moment as YYYY-MM-DD.
export function isoDate(unixSeconds: number): string {
  return new Date(unixSeconds * 1000).toISOString().slice(0, 10);
}

// The start of the next UTC day, unix seconds.
export function nextDayAt(unixSeconds: number): number {
  return (dayNumber(unixSeconds) + 1) * secondsPerDay;
}

export type GameDays = {
  // The number of the day of the game at a moment: 1 on the launch date.
  number(unixSeconds: number): number;
  // The number of the day of the game of a yyyymmdd day (utcDay of core/clock).
  numberOfDay(day: number): number;
};

// `launchDate`: YYYY-MM-DD, the UTC day 1 of the game.
export function gameDays(launchDate: string): GameDays {
  const launched = Date.parse(`${launchDate}T00:00:00Z`);

  if (!/^\d{4}-\d{2}-\d{2}$/.test(launchDate) || Number.isNaN(launched))
    throw new Error(`gameDays: the launch date ${launchDate} is not YYYY-MM-DD`);

  const launchDay = dayNumber(launched / 1000);
  const number = (unixSeconds: number) => dayNumber(unixSeconds) - launchDay + 1;

  return {
    number,
    numberOfDay: (day) => {
      const year = Math.floor(day / 10000);
      const month = Math.floor(day / 100) % 100;
      return number(Date.UTC(year, month - 1, day % 100) / 1000);
    },
  };
}
