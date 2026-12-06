import { describe, expect, it } from 'vitest';
import { utcDay } from './clock';
import { gameDays, isoDate, nextDayAt } from './gameDay';

const at = (iso: string) => Date.parse(iso) / 1000;

describe('the days of a game', () => {
  const days = gameDays('2026-12-05');

  it('counts the launch date as day 1, by UTC', () => {
    expect(days.number(at('2026-12-05T00:00:00Z'))).toBe(1);
    expect(days.number(at('2026-12-05T23:59:59Z'))).toBe(1);
    expect(days.number(at('2026-12-07T00:00:01Z'))).toBe(3);
    expect(days.numberOfDay(20261207)).toBe(3);
    expect(days.numberOfDay(utcDay(at('2027-01-01T12:00:00Z')))).toBe(28);
  });

  it('gives the date and the start of the next day', () => {
    expect(isoDate(at('2026-12-05T13:00:00Z'))).toBe('2026-12-05');
    expect(nextDayAt(at('2026-12-05T13:00:00Z'))).toBe(at('2026-12-06T00:00:00Z'));
  });

  it('refuses a launch date of another shape', () => {
    expect(() => gameDays('5.12.2026')).toThrow('YYYY-MM-DD');
  });
});
