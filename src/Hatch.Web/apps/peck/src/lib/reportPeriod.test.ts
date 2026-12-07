import { describe, expect, it } from 'vitest';
import {
  daysOf,
  dayWords,
  offsetAtNoon,
  periodBefore,
  periodOf,
  periodOfChoice,
  periodSearch,
  readerOf,
  periodWords,
  pickRefusal,
  pressedChoice,
  queryOf,
  today,
  type Period,
} from './reportPeriod';

/** Noon on the device's own calendar, so `today` reads the day written wherever the test runs. */
const at = (year: number, month: number, date: number) => new Date(year, month - 1, date, 12);

const week = (first: string): Period => ({ kind: 'week', first });
const month = (first: string): Period => ({ kind: 'month', first });
const range = (first: string, last: string): Period => ({ kind: 'range', first, last });

describe('the named choices', () => {
  const named = (now: Date) => (['this-week', 'last-week', 'this-month', 'last-month'] as const).map((choice) => daysOf(periodOfChoice(choice, now)));

  it('on a Monday starts the week that day', () => {
    expect(named(at(2026, 12, 7))).toEqual([
      { first: '2026-12-07', last: '2026-12-13' },
      { first: '2026-11-30', last: '2026-12-06' },
      { first: '2026-12-01', last: '2026-12-31' },
      { first: '2026-11-01', last: '2026-11-30' },
    ]);
  });

  it('on a Sunday ends the week that day', () => {
    expect(daysOf(periodOfChoice('this-week', at(2026, 12, 13)))).toEqual({ first: '2026-12-07', last: '2026-12-13' });
    expect(daysOf(periodOfChoice('last-week', at(2026, 12, 13)))).toEqual({ first: '2026-11-30', last: '2026-12-06' });
  });

  it('on the 1st reads the month just begun and the one before', () => {
    expect(named(at(2026, 3, 1))).toEqual([
      { first: '2026-02-23', last: '2026-03-01' },
      { first: '2026-02-16', last: '2026-02-22' },
      { first: '2026-03-01', last: '2026-03-31' },
      { first: '2026-02-01', last: '2026-02-28' },
    ]);
  });

  it('crosses a year’s end', () => {
    expect(named(at(2027, 1, 1))).toEqual([
      { first: '2026-12-28', last: '2027-01-03' },
      { first: '2026-12-21', last: '2026-12-27' },
      { first: '2027-01-01', last: '2027-01-31' },
      { first: '2026-12-01', last: '2026-12-31' },
    ]);
  });

  it('reads the device’s own day late at night', () => {
    expect(today(new Date(2026, 11, 7, 23, 59))).toBe('2026-12-07');
    expect(today(new Date(2026, 11, 7, 0, 1))).toBe('2026-12-07');
  });

  it('has a period before a week or month, and none before picked dates', () => {
    expect(periodBefore(week('2027-01-04'))).toEqual(week('2026-12-28'));
    expect(periodBefore(month('2027-01-01'))).toEqual(month('2026-12-01'));
    expect(periodBefore(range('2026-11-03', '2026-11-14'))).toBeNull();
  });
});

describe('the address', () => {
  it('holds the days, and reads them back', () => {
    for (const period of [week('2026-11-30'), month('2026-11-01'), range('2026-11-03', '2026-11-14'), range('2026-11-03', '2026-11-03')]) {
      expect(periodOf(periodSearch(period))).toEqual(period);
    }
    expect(periodSearch(week('2026-11-30'))).toBe('?week=2026-11-30');
    expect(periodSearch(month('2026-11-01'))).toBe('?month=2026-11');
    expect(periodSearch(range('2026-11-03', '2026-11-14'))).toBe('?from=2026-11-03&to=2026-11-14');
  });

  it('keeps who the report is written for, the person where it says nothing', () => {
    expect(readerOf('?week=2026-11-30')).toBe('person');
    expect(readerOf('?week=2026-11-30&for=client')).toBe('client');
    expect(readerOf('?for=other')).toBe('person');
    expect(periodSearch(week('2026-11-30'), 'client')).toBe('?week=2026-11-30&for=client');
    expect(periodSearch(month('2026-11-01'), 'client')).toBe('?month=2026-11&for=client');
    expect(periodSearch(range('2026-11-03', '2026-11-14'), 'client')).toBe('?from=2026-11-03&to=2026-11-14&for=client');
    expect(periodSearch(week('2026-11-30'), 'person')).toBe('?week=2026-11-30');
    // The period still reads back from an address that names the client.
    expect(periodOf(periodSearch(range('2026-11-03', '2026-11-14'), 'client'))).toEqual(range('2026-11-03', '2026-11-14'));
  });

  it('names no period where there is none or it is bad', () => {
    for (const search of [
      '',
      '?week=2026-12-01',
      '?week=soon',
      '?month=2026-13',
      '?month=2026-11-01',
      '?from=2026-11-14&to=2026-11-03',
      '?from=2026-02-30&to=2026-03-03',
      '?from=2026-11-03',
      '?from=2025-01-01&to=2026-12-31',
      '?week=0001-01-01',
    ]) {
      expect(periodOf(search), search).toBeNull();
    }
  });
});

describe('pickRefusal', () => {
  it('refuses a last day before the first, and more than 366 days, in a sentence', () => {
    expect(pickRefusal('2026-11-14', '2026-11-03')).toBe('The last day is before the first.');
    expect(pickRefusal('2025-01-01', '2026-01-02')).toBe('A report covers at most 366 days.');
    expect(pickRefusal('', '2026-01-02')).toBe('Pick a first day and a last day.');
  });

  it('takes one day, and 366 of them', () => {
    expect(pickRefusal('2026-11-03', '2026-11-03')).toBeNull();
    expect(pickRefusal('2025-01-01', '2026-01-01')).toBeNull();
  });
});

describe('which choice is pressed', () => {
  const now = at(2026, 12, 7);

  it('is a week or month only where it is this one or the last', () => {
    expect(pressedChoice(week('2026-12-07'), now)).toBe('this-week');
    expect(pressedChoice(week('2026-11-30'), now)).toBe('last-week');
    expect(pressedChoice(week('2026-11-23'), now)).toBeNull();
    expect(pressedChoice(month('2026-12-01'), now)).toBe('this-month');
    expect(pressedChoice(month('2026-11-01'), now)).toBe('last-month');
    expect(pressedChoice(month('2026-10-01'), now)).toBeNull();
  });

  it('is Pick dates for a range, whatever days it has', () => {
    expect(pressedChoice(range('2026-12-07', '2026-12-13'), now)).toBe('pick');
  });
});

describe('periodWords', () => {
  const now = at(2026, 12, 7);

  it('names a week, a month and picked dates', () => {
    expect(periodWords(week('2026-11-30'), now)).toBe('Week of 30 Nov');
    expect(periodWords(month('2026-11-01'), now)).toBe('November');
    expect(periodWords(range('2026-11-03', '2026-11-14'), now)).toBe('3 to 14 Nov');
    expect(periodWords(range('2026-10-28', '2026-11-03'), now)).toBe('28 Oct to 3 Nov');
    expect(periodWords(range('2026-11-03', '2026-11-03'), now)).toBe('3 Nov');
  });

  it('says a year other than this one', () => {
    expect(periodWords(week('2025-12-29'), now)).toBe('Week of 29 Dec 2025');
    expect(periodWords(month('2025-11-01'), now)).toBe('November 2025');
    expect(periodWords(range('2025-11-03', '2025-11-14'), now)).toBe('3 to 14 Nov 2025');
    expect(periodWords(range('2025-12-29', '2026-01-03'), now)).toBe('29 Dec 2025 to 3 Jan 2026');
    expect(periodWords(range('2025-11-03', '2025-11-03'), now)).toBe('3 Nov 2025');
  });

  it('names a day of the table', () => {
    expect(dayWords('2026-11-30', now)).toBe('Mon 30 Nov');
    expect(dayWords('2025-11-30', now)).toBe('Sun 30 Nov 2025');
  });
});

describe('queryOf', () => {
  it('runs from the first midnight to the one after the last, by the offset', () => {
    expect(queryOf(week('2026-11-30'), () => 0)).toEqual({ from: '2026-11-30T00:00:00.000Z', to: '2026-12-07T00:00:00.000Z', offsetMinutes: 0 });
    expect(queryOf(month('2026-11-01'), () => 120)).toEqual({ from: '2026-10-31T22:00:00.000Z', to: '2026-11-30T22:00:00.000Z', offsetMinutes: 120 });
    expect(queryOf(range('2026-12-31', '2026-12-31'), () => -300)).toEqual({
      from: '2026-12-31T05:00:00.000Z',
      to: '2027-01-01T05:00:00.000Z',
      offsetMinutes: -300,
    });
  });

  it('reads the whole period by the first day’s offset, so a clock change inside it moves no edge twice', () => {
    const query = queryOf(range('2026-03-27', '2026-03-30'), (day) => (day < '2026-03-29' ? 0 : 60));
    expect(query).toEqual({ from: '2026-03-27T00:00:00.000Z', to: '2026-03-31T00:00:00.000Z', offsetMinutes: 0 });
  });

  it('takes the device’s own offset at noon on the day', () => {
    expect(offsetAtNoon('2026-07-01') + new Date(2026, 6, 1, 12).getTimezoneOffset()).toBe(0);
    expect(queryOf(week('2026-11-30')).offsetMinutes).toBe(offsetAtNoon('2026-11-30'));
  });
});
