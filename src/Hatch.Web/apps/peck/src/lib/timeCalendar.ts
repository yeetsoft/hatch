import type { TimeSession } from '../keep/timeMonth';
import { addDays, daysOf, mondayOf, readDay, spokenDayWords, today, type Period } from './reportPeriod';
import { dayAt, hoursWords, totalHundredths } from './timeMonth';

/** The two views of the Time page. The list is the default. */
export type TimeView = 'list' | 'calendar';

/** The view an address names: the calendar only for `view=calendar`, the list for anything else. */
export const viewOf = (search: string): TimeView => (new URLSearchParams(search).get('view') === 'calendar' ? 'calendar' : 'list');

/** The day an address names, `2026-11-05`, where it is a real one, else null. */
export const dayOf = (search: string): string | null => readDay(new URLSearchParams(search).get('day'));

export type CalendarCell = { day: string; inMonth: boolean };

/**
 * A month as rows of seven days, Monday first, as a list's report starts its weeks. The days of the weeks either side
 * that are not in the month are in the rows, marked, so every row is whole.
 */
export function calendarWeeks(month: Period): CalendarCell[][] {
  const { first, last } = daysOf(month);
  const weeks: CalendarCell[][] = [];
  for (let monday = mondayOf(first); monday <= last; monday = addDays(monday, 7)) {
    weeks.push(Array.from({ length: 7 }, (_, index) => addDays(monday, index)).map((day) => ({ day, inMonth: day >= first && day <= last })));
  }
  return weeks;
}

export type CalendarDay = { sessions: TimeSession[]; hundredths: number };

/**
 * The sessions by the day they started, read by `offsetMinutes`, the oldest first inside a day: the order a day is lived in.
 * A running session is among a day's sessions and in none of its hours.
 */
export function calendarDays(sessions: readonly TimeSession[], offsetMinutes: number): Map<string, CalendarDay> {
  const days = new Map<string, TimeSession[]>();
  for (const session of [...sessions].sort((a, b) => a.startedAt - b.startedAt)) {
    const day = dayAt(session.startedAt, offsetMinutes);
    days.set(day, [...(days.get(day) ?? []), session]);
  }
  return new Map([...days.entries()].map(([day, held]) => [day, { sessions: held, hundredths: totalHundredths(held) }]));
}

const count = (sessions: number, one: string): string => `${sessions} ${one}${sessions === 1 ? '' : 's'}`;

/**
 * What a screen reader hears for a day: its date, whether it is today, how many sessions it has and their hours.
 * `Tuesday 10 November, today, 2 sessions, 3.50 hours`, or `Tuesday 10 November, no sessions`.
 */
export function daySummary(day: string, held: CalendarDay | undefined, now: Date): string {
  const sessions = held?.sessions ?? [];
  const words = [spokenDayWords(day, now)];
  if (day === today(now)) words.push('today');
  if (sessions.length === 0) {
    words.push('no sessions');
    return words.join(', ');
  }
  words.push(count(sessions.length, 'session'));
  const running = sessions.filter((session) => session.endedAt === null).length;
  if (running > 0) words.push(`${running} running`);
  words.push(`${hoursWords(held?.hundredths ?? 0)} hours`);
  return words.join(', ');
}

/** The keys that move between days. */
export const MOVING_KEYS = ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Home', 'End'] as const;

/**
 * Where focus goes from a day on a key: a day for Left and Right, a week for Up and Down, the ends of the week for Home
 * and End. A move that would leave the month leaves focus where it is, and Home and End stop at the month's own edge.
 * Null for a key that moves nothing, which the page leaves to the browser.
 */
export function moveDay(day: string, key: string, month: Period): string | null {
  const { first, last } = daysOf(month);
  const inside = (target: string) => (target >= first && target <= last ? target : day);

  switch (key) {
    case 'ArrowLeft':
      return inside(addDays(day, -1));
    case 'ArrowRight':
      return inside(addDays(day, 1));
    case 'ArrowUp':
      return inside(addDays(day, -7));
    case 'ArrowDown':
      return inside(addDays(day, 7));
    case 'Home': {
      const monday = mondayOf(day);
      return monday < first ? first : monday;
    }
    case 'End': {
      const sunday = addDays(mondayOf(day), 6);
      return sunday > last ? last : sunday;
    }
    default:
      return null;
  }
}
