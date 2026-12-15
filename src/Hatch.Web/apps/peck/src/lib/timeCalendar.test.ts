import { describe, expect, it } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import type { Period } from './reportPeriod';
import { calendarDays, calendarWeeks, dayOf, daySummary, moveDay, viewOf } from './timeCalendar';
import { timePath } from './route';

const month = (first: string): Period => ({ kind: 'month', first });
const NOVEMBER = month('2026-11-01'); // starts on a Sunday
const JUNE = month('2026-06-01'); // starts on a Monday
const NOW = new Date(2026, 10, 10, 12, 0, 0);
const at = (day: string, time: string) => Date.parse(`${day}T${time}:00Z`);
const session = (id: string, start: number, end: number | null): TimeSession => ({
  id,
  startedAt: start,
  endedAt: end,
  purpose: null,
  notes: [],
  tickets: [], lines: [],
  seconds: end === null ? null : Math.floor((end - start) / 1000),
  hours: end === null ? null : Math.round(((end - start) / 3_600_000) * 100) / 100,
  focus: null,
});

describe('viewOf and dayOf', () => {
  it('reads the calendar only for view=calendar, and the list for anything else', () => {
    expect(viewOf('?month=2026-11&view=calendar')).toBe('calendar');
    expect(viewOf('?month=2026-11')).toBe('list');
    expect(viewOf('?view=list')).toBe('list');
    expect(viewOf('?view=Calendar')).toBe('list');
    expect(viewOf('')).toBe('list');
  });

  it('reads a real day and nothing else', () => {
    expect(dayOf('?day=2026-11-05')).toBe('2026-11-05');
    expect(dayOf('?day=2026-11-31')).toBeNull();
    expect(dayOf('?day=tomorrow')).toBeNull();
    expect(dayOf('?month=2026-11')).toBeNull();
  });

  it('round-trips with timePath', () => {
    const path = timePath('2026-11', { view: 'calendar', day: '2026-11-05' });
    const search = path.slice(path.indexOf('?'));

    expect(viewOf(search)).toBe('calendar');
    expect(dayOf(search)).toBe('2026-11-05');
  });
});

describe('calendarWeeks', () => {
  it('starts every week on a Monday, so a month that starts on a Sunday is six rows', () => {
    const weeks = calendarWeeks(NOVEMBER);

    expect(weeks).toHaveLength(6);
    expect(weeks.every((week) => week.length === 7)).toBe(true);
    expect(weeks[0][0]).toEqual({ day: '2026-10-26', inMonth: false });
    expect(weeks[0][5]).toEqual({ day: '2026-10-31', inMonth: false });
    expect(weeks[0][6]).toEqual({ day: '2026-11-01', inMonth: true });
    expect(weeks[5][0]).toEqual({ day: '2026-11-30', inMonth: true });
    expect(weeks[5][1]).toEqual({ day: '2026-12-01', inMonth: false });
  });

  it('puts the 1st of a month that starts on a Monday in the first cell, and ends the grid on the last week it needs', () => {
    const weeks = calendarWeeks(JUNE);

    expect(weeks[0][0]).toEqual({ day: '2026-06-01', inMonth: true });
    expect(weeks).toHaveLength(5);
    expect(weeks[4][1]).toEqual({ day: '2026-06-30', inMonth: true });
    expect(weeks[4][2].inMonth).toBe(false);
  });

  it('is four rows for a February that starts on a Monday', () => {
    expect(calendarWeeks(month('2027-02-01'))).toHaveLength(4);
  });

  it('holds every day of the month exactly once as in the month', () => {
    const inMonth = calendarWeeks(NOVEMBER).flat().filter((cell) => cell.inMonth);

    expect(inMonth).toHaveLength(30);
  });
});

describe('calendarDays', () => {
  it('groups sessions by the day they started, oldest first, with the hours of the ended ones', () => {
    const late = session('late', at('2026-11-10', '14:00'), at('2026-11-10', '15:30'));
    const early = session('early', at('2026-11-10', '09:00'), at('2026-11-10', '11:00'));
    const other = session('other', at('2026-11-11', '09:00'), at('2026-11-11', '10:00'));

    const days = calendarDays([late, other, early], 0);

    expect(days.get('2026-11-10')?.sessions.map((s) => s.id)).toEqual(['early', 'late']);
    expect(days.get('2026-11-10')?.hundredths).toBe(350);
    expect(days.get('2026-11-11')?.hundredths).toBe(100);
    expect(days.get('2026-11-12')).toBeUndefined();
  });

  it('counts a running session in the day\'s sessions and in none of its hours', () => {
    const done = session('done', at('2026-11-10', '09:00'), at('2026-11-10', '10:00'));
    const running = session('running', at('2026-11-10', '12:00'), null);

    const day = calendarDays([done, running], 0).get('2026-11-10');

    expect(day?.sessions).toHaveLength(2);
    expect(day?.hundredths).toBe(100);
  });

  it('reads the day by the offset: a session just before midnight UTC is on the next day east of it, and the same day west of it', () => {
    const late = session('late', at('2026-11-10', '23:30'), at('2026-11-11', '00:30'));

    expect([...calendarDays([late], 0).keys()]).toEqual(['2026-11-10']);
    expect([...calendarDays([late], 60).keys()]).toEqual(['2026-11-11']);
    expect([...calendarDays([late], -300).keys()]).toEqual(['2026-11-10']);
  });
});

describe('daySummary', () => {
  it('says the date, today, how many sessions and the hours', () => {
    const held = calendarDays(
      [session('a', at('2026-11-10', '09:00'), at('2026-11-10', '11:00')), session('b', at('2026-11-10', '14:00'), at('2026-11-10', '15:30'))],
      0,
    ).get('2026-11-10');

    expect(daySummary('2026-11-10', held, NOW)).toBe('Tuesday 10 November, today, 2 sessions, 3.50 hours');
  });

  it('says no sessions where a day has none, and leaves today out of another day', () => {
    expect(daySummary('2026-11-09', undefined, NOW)).toBe('Monday 9 November, no sessions');
    expect(daySummary('2026-11-10', undefined, NOW)).toBe('Tuesday 10 November, today, no sessions');
  });

  it('says one session in the singular, and a running one', () => {
    const held = calendarDays([session('a', at('2026-11-09', '09:00'), null)], 0).get('2026-11-09');

    expect(daySummary('2026-11-09', held, NOW)).toBe('Monday 9 November, 1 session, 1 running, 0.00 hours');
  });

  it('says the year where it is not this one', () => {
    expect(daySummary('2025-11-10', undefined, NOW)).toBe('Monday 10 November 2025, no sessions');
  });
});

describe('moveDay', () => {
  it('moves a day with Left and Right and a week with Up and Down', () => {
    expect(moveDay('2026-11-10', 'ArrowLeft', NOVEMBER)).toBe('2026-11-09');
    expect(moveDay('2026-11-10', 'ArrowRight', NOVEMBER)).toBe('2026-11-11');
    expect(moveDay('2026-11-10', 'ArrowUp', NOVEMBER)).toBe('2026-11-03');
    expect(moveDay('2026-11-10', 'ArrowDown', NOVEMBER)).toBe('2026-11-17');
  });

  it('goes to the ends of the week with Home and End', () => {
    expect(moveDay('2026-11-11', 'Home', NOVEMBER)).toBe('2026-11-09');
    expect(moveDay('2026-11-11', 'End', NOVEMBER)).toBe('2026-11-15');
  });

  it('leaves focus where it is at the edges of the month', () => {
    expect(moveDay('2026-11-01', 'ArrowLeft', NOVEMBER)).toBe('2026-11-01');
    expect(moveDay('2026-11-01', 'ArrowUp', NOVEMBER)).toBe('2026-11-01');
    expect(moveDay('2026-11-30', 'ArrowRight', NOVEMBER)).toBe('2026-11-30');
    expect(moveDay('2026-11-28', 'ArrowDown', NOVEMBER)).toBe('2026-11-28');
  });

  it('stops Home and End at the month\'s own edge, where the week runs past it', () => {
    expect(moveDay('2026-11-04', 'Home', NOVEMBER)).toBe('2026-11-02');
    expect(moveDay('2026-11-01', 'Home', NOVEMBER)).toBe('2026-11-01');
    expect(moveDay('2026-11-30', 'End', NOVEMBER)).toBe('2026-11-30');
    expect(moveDay('2026-06-30', 'Home', JUNE)).toBe('2026-06-29');
  });

  it('is null for a key that moves nothing', () => {
    expect(moveDay('2026-11-10', 'a', NOVEMBER)).toBeNull();
    expect(moveDay('2026-11-10', 'Tab', NOVEMBER)).toBeNull();
  });
});
