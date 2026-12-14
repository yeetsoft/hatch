import { describe, expect, it } from 'vitest';
import { atToday, fromLocalInput, hoursMinutes, latestEnd, ranOver24Hours, runMs, toHhmm, toLocalInput } from './clockTime';

const now = new Date(2026, 11, 5, 14, 30);

describe('atToday', () => {
  it('is today where the time has already been', () => {
    expect(atToday('09:15', now)).toEqual(new Date(2026, 11, 5, 9, 15));
  });

  it('is yesterday where the time is ahead of now', () => {
    expect(atToday('16:00', now)).toEqual(new Date(2026, 11, 4, 16, 0));
  });

  it('is now where the time is this minute', () => {
    expect(atToday('14:30', now)).toEqual(now);
  });

  it('is always within 24 hours back', () => {
    for (const hhmm of ['00:00', '08:00', '14:31', '23:59']) {
      const at = atToday(hhmm, now)!;
      expect(now.getTime() - at.getTime()).toBeGreaterThanOrEqual(0);
      expect(now.getTime() - at.getTime()).toBeLessThan(24 * 60 * 60 * 1000);
    }
  });

  it('reads nothing that is not a time', () => {
    expect(atToday('', now)).toBeNull();
    expect(atToday('25:00', now)).toBeNull();
    expect(atToday('9:75', now)).toBeNull();
    expect(atToday('nine', now)).toBeNull();
  });
});

describe('inputs', () => {
  it('writes a moment as a time and as a date and time, locally', () => {
    const at = new Date(2026, 0, 3, 7, 5);
    expect(toHhmm(at)).toBe('07:05');
    expect(toLocalInput(at)).toBe('2026-01-03T07:05');
  });

  it('reads a datetime-local value back', () => {
    expect(fromLocalInput('2026-01-03T07:05')).toEqual(new Date(2026, 0, 3, 7, 5));
    expect(fromLocalInput('')).toBeNull();
    expect(fromLocalInput('2026-01-03')).toBeNull();
  });
});

describe('how long a session has run', () => {
  const started = new Date(2026, 11, 5, 9, 0).toISOString();

  it('counts from the start and never goes below nothing', () => {
    expect(runMs(started, now)).toBe(5.5 * 60 * 60 * 1000);
    expect(runMs(new Date(2026, 11, 6).toISOString(), now)).toBe(0);
  });

  it('is over 24 hours only past 24 hours', () => {
    expect(ranOver24Hours(new Date(2026, 11, 4, 14, 30).toISOString(), now)).toBe(false);
    expect(ranOver24Hours(new Date(2026, 11, 4, 14, 29).toISOString(), now)).toBe(true);
  });

  it('may end at now, or 24 hours after the start where that is sooner', () => {
    expect(latestEnd(started, now)).toEqual(now);
    const long = new Date(2026, 11, 1, 9, 0);
    expect(latestEnd(long.toISOString(), now)).toEqual(new Date(2026, 11, 2, 9, 0));
  });
});

describe('hoursMinutes', () => {
  it('floors to the minute', () => {
    expect(hoursMinutes(0)).toBe('0h 0m');
    expect(hoursMinutes(59_999)).toBe('0h 0m');
    expect(hoursMinutes(4 * 60_000)).toBe('0h 4m');
    expect(hoursMinutes(65 * 60_000)).toBe('1h 5m');
    expect(hoursMinutes(26 * 60 * 60_000 + 30 * 60_000)).toBe('26h 30m');
  });

  it('reads nothing that is not a length as a length', () => {
    expect(hoursMinutes(-5)).toBe('0h 0m');
    expect(hoursMinutes(Number.NaN)).toBe('0h 0m');
  });
});
