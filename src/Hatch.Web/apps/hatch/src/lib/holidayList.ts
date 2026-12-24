import { defaultOn, HOLIDAYS, hasLook, nextFalls } from '@hatch/ui/holiday';
import type { Holiday, HolidayAnswer } from '@hatch/ui/holiday';

const DAY = 86_400_000;
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const;

/** What a write to `/api/holidays` carries: the looks switch, or some holidays' choices (`null` forgets one). */
export interface HolidaysBody {
  enabled?: boolean;
  choices?: Record<string, boolean | null>;
}

/** Nothing heard yet: every holiday on its kind's default, until the installation answers. */
export const UNHEARD: HolidayAnswer = { enabled: true, choices: {} };

/** One row of the year: a holiday that has a look, its next date, and the days to it. */
export interface HolidayRow {
  holiday: Holiday;
  date: Date;
  days: number;
}

/** The holidays that have a look, soonest next date first. A tie keeps the calendar's order. */
export function listedHolidays(today: Date): HolidayRow[] {
  const midnight = new Date(today.getFullYear(), today.getMonth(), today.getDate()).getTime();
  return HOLIDAYS.filter((holiday) => hasLook(holiday.id))
    .map((holiday) => {
      const date = nextFalls(holiday, today);
      return { holiday, date, days: Math.round((date.getTime() - midnight) / DAY) };
    })
    .sort((a, b) => a.days - b.days);
}

/** `Today`, `Tomorrow` or `In 52 days`. */
export function untilWords(days: number): string {
  if (days === 0) return 'Today';
  if (days === 1) return 'Tomorrow';
  return `In ${days} days`;
}

/** `Dec 24`, and the year too when it is not this one. A fixed English month list, so a test does not depend on the locale. */
export function dateWords(date: Date, today: Date): string {
  const day = `${MONTHS[date.getMonth()]} ${date.getDate()}`;
  return date.getFullYear() === today.getFullYear() ? day : `${day}, ${date.getFullYear()}`;
}

/** Whether the installation keeps this holiday: the answer's own choice, else its kind's default. */
export function chosen(answer: HolidayAnswer, holiday: Holiday): boolean {
  return Object.hasOwn(answer.choices, holiday.id) ? answer.choices[holiday.id] : defaultOn(holiday.kind);
}

/** One switch: that holiday alone. */
export const switchBody = (id: string, on: boolean): HolidaysBody => ({ choices: { [id]: on } });

/** The looks switch alone. */
export const looksBody = (enabled: boolean): HolidaysBody => ({ enabled });

/** All on or All off: every holiday in the list, and no other. */
export const allBody = (rows: readonly HolidayRow[], on: boolean): HolidaysBody => ({
  choices: Object.fromEntries(rows.map(({ holiday }) => [holiday.id, on])),
});

/** Defaults: forget every stored choice, the ones for holidays with no look yet included. */
export const defaultsBody = (answer: HolidayAnswer): HolidaysBody => ({
  choices: Object.fromEntries(Object.keys(answer.choices).map((id) => [id, null])),
});
