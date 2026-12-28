/* The calendar: every rule against known dates, the Easter window, and the
   order a clash would resolve in. Plain Node; no clock is read. */
import { describe, expect, it } from 'vitest';
import { dateIn, defaultOn, easterSunday, HOLIDAYS, holidayOn, nextFalls, type Holiday } from '@hatch/ui/holiday';

const ymd = (date: Date) => [date.getFullYear(), date.getMonth() + 1, date.getDate()];
const dateOf = (id: string, year: number) => {
  const holiday = HOLIDAYS.find((h) => h.id === id);
  if (!holiday) throw new Error(`no holiday ${id}`);
  return ymd(dateIn(year, holiday.rule));
};

describe('the calendar', () => {
  it('lists seventeen holidays, January first', () => {
    expect(HOLIDAYS).toHaveLength(17);
    expect(HOLIDAYS[0].id).toBe('new-years-day');
    expect(HOLIDAYS[16].id).toBe('new-years-eve');
    expect(new Set(HOLIDAYS.map((h) => h.id)).size).toBe(17);
  });

  it('works out the dates in 2026', () => {
    expect(ymd(easterSunday(2026))).toEqual([2026, 4, 5]);
    expect(dateOf('mlk-day', 2026)).toEqual([2026, 1, 19]);
    expect(dateOf('presidents-day', 2026)).toEqual([2026, 2, 16]);
    expect(dateOf('memorial-day', 2026)).toEqual([2026, 5, 25]);
    expect(dateOf('labor-day', 2026)).toEqual([2026, 9, 7]);
    expect(dateOf('second-monday-of-october', 2026)).toEqual([2026, 10, 12]);
    expect(dateOf('thanksgiving', 2026)).toEqual([2026, 11, 26]);
  });

  // Known dates for the moving holidays; the fixed ones are the rule itself.
  const KNOWN: Record<number, Record<string, number[]>> = {
    2024: { easter: [2024, 3, 31], 'mlk-day': [2024, 1, 15], 'presidents-day': [2024, 2, 19], 'memorial-day': [2024, 5, 27], 'labor-day': [2024, 9, 2], 'second-monday-of-october': [2024, 10, 14], thanksgiving: [2024, 11, 28] },
    2025: { easter: [2025, 4, 20], 'mlk-day': [2025, 1, 20], 'presidents-day': [2025, 2, 17], 'memorial-day': [2025, 5, 26], 'labor-day': [2025, 9, 1], 'second-monday-of-october': [2025, 10, 13], thanksgiving: [2025, 11, 27] },
    2026: { easter: [2026, 4, 5], 'mlk-day': [2026, 1, 19], 'presidents-day': [2026, 2, 16], 'memorial-day': [2026, 5, 25], 'labor-day': [2026, 9, 7], 'second-monday-of-october': [2026, 10, 12], thanksgiving: [2026, 11, 26] },
    2027: { easter: [2027, 3, 28], 'mlk-day': [2027, 1, 18], 'presidents-day': [2027, 2, 15], 'memorial-day': [2027, 5, 31], 'labor-day': [2027, 9, 6], 'second-monday-of-october': [2027, 10, 11], thanksgiving: [2027, 11, 25] },
  };

  it.each(Object.keys(KNOWN).map(Number))('puts every holiday on its day in %i', (year) => {
    for (const holiday of HOLIDAYS) {
      const known = KNOWN[year][holiday.id];
      const expected = known ?? ('fixed' in holiday.rule ? [year, holiday.rule.fixed[0], holiday.rule.fixed[1]] : null);
      expect(expected, `${holiday.id} has no known date in ${year}`).not.toBeNull();
      expect(dateOf(holiday.id, year), `${holiday.id} ${year}`).toEqual(expected);
      // and the lookup agrees with the rule
      expect(holidayOn(new Date(year, expected![1] - 1, expected![2]))?.id).toBe(holiday.id);
    }
  });

  it('keeps Easter between March 22 and April 25, 1990 to 2200', () => {
    for (let year = 1990; year <= 2200; year++) {
      const easter = easterSunday(year);
      expect(easter.getDay(), `Easter ${year} is a Sunday`).toBe(0);
      const day = easter.getMonth() * 31 + easter.getDate();
      expect(day, `Easter ${year}`).toBeGreaterThanOrEqual(2 * 31 + 22);
      expect(day, `Easter ${year}`).toBeLessThanOrEqual(3 * 31 + 25);
    }
  });

  it('puts no two holidays on one day, 1990 to 2200', () => {
    for (let year = 1990; year <= 2200; year++) {
      const seen = new Map<string, string>();
      for (const holiday of HOLIDAYS) {
        const key = ymd(dateIn(year, holiday.rule)).join('-');
        expect(seen.get(key), `${holiday.id} and ${seen.get(key)} on ${key}`).toBeUndefined();
        seen.set(key, holiday.id);
      }
    }
  });

  it('puts a celebration before an observance, then the list order', () => {
    const rule = { fixed: [3, 3] } as const;
    const make = (id: string, kind: Holiday['kind']): Holiday => ({ id, name: id, kind, when: 'March 3', rule });
    const day = new Date(2026, 2, 3);
    expect(holidayOn(day, [make('obs', 'observance'), make('cel', 'celebration')])?.id).toBe('cel');
    expect(holidayOn(day, [make('cel', 'celebration'), make('obs', 'observance')])?.id).toBe('cel');
    expect(holidayOn(day, [make('first', 'observance'), make('second', 'observance')])?.id).toBe('first');
    expect(holidayOn(day, [make('first', 'celebration'), make('second', 'celebration')])?.id).toBe('first');
  });

  it('gives none on a day in no holiday, whatever the time of day', () => {
    expect(holidayOn(new Date(2026, 2, 3))).toBeNull();
    expect(holidayOn(new Date(2026, 11, 26))).toBeNull();
    expect(holidayOn(new Date(2026, 11, 25, 23, 59, 59))?.id).toBe('christmas-day');
    expect(holidayOn(new Date(2026, 11, 25, 0, 0, 0))?.id).toBe('christmas-day');
  });

  it('turns celebrations on and observances off by default', () => {
    expect(defaultOn('celebration')).toBe(true);
    expect(defaultOn('observance')).toBe(false);
  });
});

describe('nextFalls', () => {
  const holiday = (id: string) => HOLIDAYS.find((h) => h.id === id)!;

  it('answers the same day for a holiday that is today, at any hour', () => {
    expect(ymd(nextFalls(holiday('christmas-eve'), new Date(2026, 11, 24, 0, 0, 0)))).toEqual([2026, 12, 24]);
    expect(ymd(nextFalls(holiday('christmas-eve'), new Date(2026, 11, 24, 23, 59)))).toEqual([2026, 12, 24]);
  });

  it('answers this year for a day still to come, and next year for one gone by', () => {
    expect(ymd(nextFalls(holiday('christmas-day'), new Date(2026, 11, 24, 9)))).toEqual([2026, 12, 25]);
    expect(ymd(nextFalls(holiday('christmas-eve'), new Date(2026, 11, 25, 9)))).toEqual([2027, 12, 24]);
  });

  it('follows a rule that moves, in the year it lands in', () => {
    expect(ymd(nextFalls(holiday('easter'), new Date(2026, 3, 6)))).toEqual(ymd(easterSunday(2027)));
    expect(ymd(nextFalls(holiday('thanksgiving'), new Date(2026, 0, 5)))).toEqual([2026, 11, 26]);
  });
});
