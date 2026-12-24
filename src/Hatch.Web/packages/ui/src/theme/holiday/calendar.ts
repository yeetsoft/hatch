/* The calendar of holidays, with no React and no clock in it.
   ---------------------------------------------------------------------------
   Seventeen days a year, in the order a year runs. Every function takes the
   `Date` it is asked about, and none reads the clock, so a test (or a caller
   with a different idea of "today") passes the day it means. Dates are local:
   a holiday is a calendar day where the person is. */

export type HolidayKind = 'celebration' | 'observance';

/** How a holiday's date is worked out. `month` is 1 to 12 and `weekday` is 0 (Sunday) to 6. */
export type HolidayRule =
  | { fixed: readonly [month: number, day: number] }
  | { easter: true }
  /** The `n`th `weekday` of `month`. */
  | { nth: readonly [n: number, weekday: number, month: number] }
  /** The last `weekday` of `month`. */
  | { last: readonly [weekday: number, month: number] };

export interface Holiday {
  id: string;
  name: string;
  kind: HolidayKind;
  /** The rule, in words. */
  when: string;
  rule: HolidayRule;
}

/** In the order of a year, January first. */
export const HOLIDAYS: readonly Holiday[] = [
  { id: 'new-years-day', name: "New Year's Day", kind: 'celebration', when: 'January 1', rule: { fixed: [1, 1] } },
  { id: 'mlk-day', name: 'Martin Luther King Jr. Day', kind: 'observance', when: 'Third Monday of January', rule: { nth: [3, 1, 1] } },
  { id: 'valentines-day', name: "Valentine's Day", kind: 'celebration', when: 'February 14', rule: { fixed: [2, 14] } },
  { id: 'presidents-day', name: "Presidents' Day", kind: 'observance', when: 'Third Monday of February', rule: { nth: [3, 1, 2] } },
  { id: 'st-patricks-day', name: "St. Patrick's Day", kind: 'celebration', when: 'March 17', rule: { fixed: [3, 17] } },
  { id: 'easter', name: 'Easter', kind: 'celebration', when: 'Easter Sunday', rule: { easter: true } },
  { id: 'memorial-day', name: 'Memorial Day', kind: 'observance', when: 'Last Monday of May', rule: { last: [1, 5] } },
  { id: 'juneteenth', name: 'Juneteenth', kind: 'observance', when: 'June 19', rule: { fixed: [6, 19] } },
  { id: 'independence-day', name: 'Independence Day', kind: 'celebration', when: 'July 4', rule: { fixed: [7, 4] } },
  { id: 'labor-day', name: 'Labor Day', kind: 'observance', when: 'First Monday of September', rule: { nth: [1, 1, 9] } },
  {
    id: 'second-monday-of-october',
    name: "Columbus Day / Indigenous Peoples' Day",
    kind: 'observance',
    when: 'Second Monday of October',
    rule: { nth: [2, 1, 10] },
  },
  { id: 'halloween', name: 'Halloween', kind: 'celebration', when: 'October 31', rule: { fixed: [10, 31] } },
  { id: 'veterans-day', name: 'Veterans Day', kind: 'observance', when: 'November 11', rule: { fixed: [11, 11] } },
  { id: 'thanksgiving', name: 'Thanksgiving', kind: 'celebration', when: 'Fourth Thursday of November', rule: { nth: [4, 4, 11] } },
  { id: 'christmas-eve', name: 'Christmas Eve', kind: 'celebration', when: 'December 24', rule: { fixed: [12, 24] } },
  { id: 'christmas-day', name: 'Christmas Day', kind: 'celebration', when: 'December 25', rule: { fixed: [12, 25] } },
  { id: 'new-years-eve', name: "New Year's Eve", kind: 'celebration', when: 'December 31', rule: { fixed: [12, 31] } },
];

/** Easter Sunday by the Western reckoning: the anonymous Gregorian algorithm. */
export function easterSunday(year: number): Date {
  const a = year % 19;
  const b = Math.floor(year / 100);
  const c = year % 100;
  const d = Math.floor(b / 4);
  const e = b % 4;
  const f = Math.floor((b + 8) / 25);
  const g = Math.floor((b - f + 1) / 3);
  const h = (19 * a + b - d - g + 15) % 30;
  const i = Math.floor(c / 4);
  const k = c % 4;
  const l = (32 + 2 * e + 2 * i - h - k) % 7;
  const m = Math.floor((a + 11 * h + 22 * l) / 451);
  const month = Math.floor((h + l - 7 * m + 114) / 31);
  const day = ((h + l - 7 * m + 114) % 31) + 1;
  return new Date(year, month - 1, day);
}

/** The date `rule` names in `year`. */
export function dateIn(year: number, rule: HolidayRule): Date {
  if ('fixed' in rule) return new Date(year, rule.fixed[0] - 1, rule.fixed[1]);
  if ('easter' in rule) return easterSunday(year);
  if ('nth' in rule) {
    const [n, weekday, month] = rule.nth;
    const first = new Date(year, month - 1, 1).getDay();
    return new Date(year, month - 1, 1 + ((weekday - first + 7) % 7) + (n - 1) * 7);
  }
  const [weekday, month] = rule.last;
  const end = new Date(year, month, 0); // the month's last day
  return new Date(year, month - 1, end.getDate() - ((end.getDay() - weekday + 7) % 7));
}

/** Whether `date` falls on the day `rule` names in its own year. */
function isOn(rule: HolidayRule, date: Date): boolean {
  const day = dateIn(date.getFullYear(), rule);
  return day.getMonth() === date.getMonth() && day.getDate() === date.getDate();
}

/**
 * The holiday on `date`, or null. A celebration comes before an observance,
 * then the list's order. No two holidays share a day today (checked 1990 to
 * 2200); the order says what would win if one ever did. `holidays` is a
 * parameter so a test can hand over a pair that does clash.
 */
export function holidayOn(date: Date, holidays: readonly Holiday[] = HOLIDAYS): Holiday | null {
  const today = holidays.filter((holiday) => isOn(holiday.rule, date));
  return today.find((holiday) => holiday.kind === 'celebration') ?? today[0] ?? null;
}

/** Whether a holiday of this kind is on until somebody says otherwise: celebrations are, observances are not. */
export function defaultOn(kind: HolidayKind): boolean {
  return kind === 'celebration';
}

/**
 * The first day `holiday` falls on or after `today`'s own local midnight, this year or next. A holiday falling on
 * `today` itself answers that day, so `Today` and `In 52 days` come from the same arithmetic.
 */
export function nextFalls(holiday: Holiday, today: Date): Date {
  const midnight = new Date(today.getFullYear(), today.getMonth(), today.getDate());
  const thisYear = dateIn(midnight.getFullYear(), holiday.rule);
  return thisYear.getTime() >= midnight.getTime() ? thisYear : dateIn(midnight.getFullYear() + 1, holiday.rule);
}
