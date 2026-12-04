// The time of the server in unix seconds: the client never decides the time of a record.
export function unixNow(): number {
  return Math.floor(Date.now() / 1000);
}

// The UTC day of a unix time as yyyymmdd: the key of a board of a day, of a post of a day.
export function utcDay(unixSeconds: number): number {
  const date = new Date(unixSeconds * 1000);
  return date.getUTCFullYear() * 10000 + (date.getUTCMonth() + 1) * 100 + date.getUTCDate();
}
