import { describe, expect, it } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import { dayAt, exactWords, groupByDay, hoursWords, hundredths, isLong, monthOf, namesMonth, roundedAwayFromExact, sessionsQuery, shortDate, totalHundredths } from './timeMonth';

const NOW = new Date(2026, 11, 14, 10, 0, 0);
const utc = (day: string, time: string) => Date.parse(`${day}T${time}:00Z`);
const session = (id: string, start: number, end: number | null, hours: number | null = end === null ? null : (end - start) / 3_600_000): TimeSession => ({
  id,
  startedAt: start,
  endedAt: end,
  purpose: null,
  notes: [],
  tickets: [], lines: [],
  seconds: end === null ? null : Math.floor((end - start) / 1000),
  hours,
  focus: null,
});

describe('monthOf', () => {
  it('is the month the address names', () => {
    expect(monthOf('?month=2026-11', NOW)).toEqual({ kind: 'month', first: '2026-11-01' });
    expect(namesMonth('?month=2026-11')).toBe(true);
  });

  it('is this month where the address names none, or names a week or a range', () => {
    for (const search of ['', '?month=nope', '?week=2026-11-30', '?from=2026-11-01&to=2026-11-05']) {
      expect(monthOf(search, NOW)).toEqual({ kind: 'month', first: '2026-12-01' });
    }
    expect(namesMonth('')).toBe(false);
    expect(namesMonth('?week=2026-11-30')).toBe(false);
  });
});

describe('sessionsQuery', () => {
  it('asks for the first and last day of the month, whole, read by the device’s offset', () => {
    const query = sessionsQuery({ kind: 'month', first: '2026-02-01' });

    expect(query.from).toBe('2026-02-01');
    expect(query.to).toBe('2026-02-28');
    expect(query.offsetMinutes).toBe(-new Date(2026, 1, 1, 12).getTimezoneOffset());
  });
});

describe('hours', () => {
  it('are a session’s hours, converted to hundredths - Hatch has already rounded them', () => {
    expect(hundredths(session('a', utc('2026-11-30', '09:00'), utc('2026-11-30', '11:30')))).toBe(250);
    expect(hundredths(session('b', 0, 1000 * 60 * 20))).toBe(33);
    expect(hundredths(session('c', 0, 1000 * 60 * 50))).toBe(83);
  });

  it('reads hours as given, applying no rule of its own', () => {
    expect(hundredths(session('a', 0, 3_600_000, 0.5))).toBe(50);
  });

  it('are none for a running session, which is in no total', () => {
    const ended = session('a', 0, 3_600_000);
    const running = session('r', 0, null);

    expect(hundredths(running)).toBe(0);
    expect(totalHundredths([ended, running])).toBe(100);
  });

  it('add up from the figures drawn, so a total is always the sum of its parts', () => {
    const third = [0, 1, 2].map((i) => session(String(i), i * 10_000_000, i * 10_000_000 + 1000 * 60 * 20));

    expect(third.map(hundredths)).toEqual([33, 33, 33]);
    expect(hoursWords(totalHundredths(third))).toBe('0.99');
  });

  it('are written to two places', () => {
    expect(hoursWords(250)).toBe('2.50');
    expect(hoursWords(0)).toBe('0.00');
    expect(hoursWords(1205)).toBe('12.05');
  });
});

describe('exactWords', () => {
  it('writes seconds as minutes:seconds, minutes rounded down', () => {
    expect(exactWords(157)).toBe('0:02');
    expect(exactWords(9437)).toBe('2:37');
    expect(exactWords(3600)).toBe('1:00');
    expect(exactWords(0)).toBe('0:00');
  });
});

describe('roundedAwayFromExact', () => {
  it('is false with no rounding chosen, whatever the figures say', () => {
    expect(roundedAwayFromExact({ seconds: 449, hours: 0 }, 'none')).toBe(false);
  });

  it('is false for a running session', () => {
    expect(roundedAwayFromExact({ seconds: null, hours: null }, 'quarter')).toBe(false);
  });

  it('is true where rounding moved the figure, and false where it did not', () => {
    expect(roundedAwayFromExact({ seconds: 9437, hours: 2.5 }, 'quarter')).toBe(true);
    expect(roundedAwayFromExact({ seconds: 9000, hours: 2.5 }, 'quarter')).toBe(false);
  });
});

describe('groupByDay', () => {
  it('groups by the day a session started, newest day first and newest session first inside it', () => {
    const days = groupByDay(
      [
        session('old', utc('2026-11-03', '09:00'), utc('2026-11-03', '10:00')),
        session('am', utc('2026-11-30', '08:00'), utc('2026-11-30', '09:30')),
        session('pm', utc('2026-11-30', '13:00'), utc('2026-11-30', '14:00')),
      ],
      0,
    );

    expect(days.map((day) => day.day)).toEqual(['2026-11-30', '2026-11-03']);
    expect(days[0].sessions.map((s) => s.id)).toEqual(['pm', 'am']);
    expect(days[0].hundredths).toBe(250);
    expect(days[1].hundredths).toBe(100);
  });

  it('files a session that crosses midnight under the day it started', () => {
    const [day, ...rest] = groupByDay([session('late', utc('2026-11-30', '23:00'), utc('2026-12-01', '01:00'))], 0);

    expect(rest).toEqual([]);
    expect(day.day).toBe('2026-11-30');
  });

  it('reads the days by the offset sent, not by the zone of each moment', () => {
    const late = session('late', utc('2026-11-30', '23:30'), utc('2026-12-01', '00:30'));

    expect(groupByDay([late], 0)[0].day).toBe('2026-11-30');
    expect(groupByDay([late], 120)[0].day).toBe('2026-12-01');
    expect(groupByDay([late], -300)[0].day).toBe('2026-11-30');
  });

  it('lists a running session first, and counts none of it in its day', () => {
    const [day] = groupByDay([session('done', utc('2026-12-14', '06:00'), utc('2026-12-14', '08:00')), session('run', utc('2026-12-14', '09:00'), null)], 0);

    expect(day.sessions.map((s) => s.id)).toEqual(['run', 'done']);
    expect(day.hundredths).toBe(200);
  });

  it('is nothing for no sessions', () => {
    expect(groupByDay([], 0)).toEqual([]);
  });
});

describe('dayAt and shortDate', () => {
  it('read a moment by an offset', () => {
    expect(dayAt(utc('2026-11-30', '23:30'), 120)).toBe('2026-12-01');
    expect(shortDate(utc('2026-11-30', '23:30'), 120)).toBe('1 Dec');
    expect(shortDate(utc('2026-11-30', '23:30'), 0)).toBe('30 Nov');
  });
});

describe('isLong', () => {
  it('folds a note of more than six lines', () => {
    expect(isLong('1\n2\n3\n4\n5\n6')).toBe(false);
    expect(isLong('1\n2\n3\n4\n5\n6\n7')).toBe(true);
  });

  it('folds a note of more than 400 characters', () => {
    expect(isLong('x'.repeat(400))).toBe(false);
    expect(isLong('x'.repeat(401))).toBe(true);
  });
});
