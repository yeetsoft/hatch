/**
 * The period a report covers, and the address that holds it. A day is a string,
 * `2026-11-30`, and means that day on the device's own calendar. The arithmetic
 * on days is done in UTC, so no clock change can move one.
 */
export type Period =
  /** Seven days from a Monday. */
  | { kind: 'week'; first: string }
  /** A whole calendar month, from its first. */
  | { kind: 'month'; first: string }
  | { kind: 'range'; first: string; last: string };

/** The choices of the period control, in the order it draws them. */
export type Choice = 'this-week' | 'last-week' | 'this-month' | 'last-month' | 'pick';

/** Who a report is written for: the person reading it, or the client it is sent to. */
export type Reader = 'person' | 'client';

/** The most days a report covers; Hatch refuses more. */
export const MOST_DAYS = 366;

/** What the report is asked for: two instants and the offset they and every day are read by. */
export type ReportQuery = { from: string; to: string; offsetMinutes: number };

const DAY_MS = 86_400_000;
export const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
const WEEKDAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

const parts = (day: string) => ({ year: Number(day.slice(0, 4)), month: Number(day.slice(5, 7)), date: Number(day.slice(8, 10)) });

const utc = (day: string): number => {
  const { year, month, date } = parts(day);
  return Date.UTC(year, month - 1, date);
};

const dayAt = (ms: number): string => new Date(ms).toISOString().slice(0, 10);

export const addDays = (day: string, count: number): string => dayAt(utc(day) + count * DAY_MS);

const addMonths = (first: string, count: number): string => {
  const { year, month } = parts(first);
  return dayAt(Date.UTC(year, month - 1 + count, 1));
};

/** The Monday on or before a day. */
export const mondayOf = (day: string): string => addDays(day, -((new Date(utc(day)).getUTCDay() + 6) % 7));

/** The day it is on the device. */
export function today(now: Date): string {
  const two = (value: number) => String(value).padStart(2, '0');
  return `${now.getFullYear()}-${two(now.getMonth() + 1)}-${two(now.getDate())}`;
}

/** `text` where it is a real day this century or near it, else null. */
export function readDay(text: string | null): string | null {
  if (text === null || !/^\d{4}-\d{2}-\d{2}$/.test(text)) return null;
  const { year } = parts(text);
  return year >= 1970 && year <= 2999 && dayAt(utc(text)) === text ? text : null;
}

export const thisWeek = (now: Date): Period => ({ kind: 'week', first: mondayOf(today(now)) });

export const thisMonth = (now: Date): Period => ({ kind: 'month', first: `${today(now).slice(0, 7)}-01` });

/** The week or month before; a range has none to be compared with. */
export function periodBefore(period: Period): Period | null {
  if (period.kind === 'week') return { kind: 'week', first: addDays(period.first, -7) };
  if (period.kind === 'month') return { kind: 'month', first: addMonths(period.first, -1) };
  return null;
}

/** The period a named choice stands for today. */
export function periodOfChoice(choice: Exclude<Choice, 'pick'>, now: Date): Period {
  const current = choice.endsWith('week') ? thisWeek(now) : thisMonth(now);
  return choice.startsWith('this') ? current : (periodBefore(current) as Period);
}

/** The first and last day of a period, both inside it. */
export function daysOf(period: Period): { first: string; last: string } {
  if (period.kind === 'week') return { first: period.first, last: addDays(period.first, 6) };
  if (period.kind === 'month') return { first: period.first, last: addDays(addMonths(period.first, 1), -1) };
  return { first: period.first, last: period.last };
}

/** Why two picked days make no period, as a sentence; null where they make one. */
export function pickRefusal(first: string, last: string): string | null {
  if (readDay(first) === null || readDay(last) === null) return 'Pick a first day and a last day.';
  if (last < first) return 'The last day is before the first.';
  if ((utc(last) - utc(first)) / DAY_MS + 1 > MOST_DAYS) return `A report covers at most ${MOST_DAYS} days.`;
  return null;
}

/** The period an address's query names: `?week=`, `?month=` or `?from=&to=`. Null where it names none that can be. */
export function periodOf(search: string): Period | null {
  const query = new URLSearchParams(search);

  const week = readDay(query.get('week'));
  if (week !== null) return mondayOf(week) === week ? { kind: 'week', first: week } : null;

  const month = query.get('month');
  const first = readDay(month === null ? null : `${month}-01`);
  if (first !== null) return { kind: 'month', first };

  const from = query.get('from') ?? '';
  const to = query.get('to') ?? '';
  return pickRefusal(from, to) === null ? { kind: 'range', first: from, last: to } : null;
}

/** The reader an address's query names: `?for=client`, and the person where it says nothing else. */
export function readerOf(search: string): Reader {
  return new URLSearchParams(search).get('for') === 'client' ? 'client' : 'person';
}

/** The query that holds a period, `?` included, and the client's version where it is read. It names days, never "this week", so an old link keeps its own. */
export function periodSearch(period: Period, reader: Reader = 'person'): string {
  const base =
    period.kind === 'week' ? `?week=${period.first}` : period.kind === 'month' ? `?month=${period.first.slice(0, 7)}` : `?from=${period.first}&to=${period.last}`;
  return reader === 'client' ? `${base}&for=client` : base;
}

/** Which choice reads as pressed: a week or month only where it is this one or the last, a range always Pick dates. */
export function pressedChoice(period: Period, now: Date): Choice | null {
  if (period.kind === 'range') return 'pick';
  const named: Exclude<Choice, 'pick'>[] = period.kind === 'week' ? ['this-week', 'last-week'] : ['this-month', 'last-month'];
  return named.find((choice) => periodOfChoice(choice, now).first === period.first) ?? null;
}

/** `30 Nov`, with its year where asked. */
export function dateWords(day: string, withYear: boolean): string {
  const { year, month, date } = parts(day);
  const words = `${date} ${MONTHS[month - 1].slice(0, 3)}`;
  return withYear ? `${words} ${year}` : words;
}

/** A day of the table: `Mon 30 Nov`, its year said where it is not this one. */
export function dayWords(day: string, now: Date): string {
  return `${WEEKDAYS[new Date(utc(day)).getUTCDay()]} ${dateWords(day, parts(day).year !== now.getFullYear())}`;
}

/** What the masthead calls a period: `Week of 30 Nov`, `November`, `3 to 14 Nov`. A year other than this one is said. */
export function periodWords(period: Period, now: Date): string {
  const { first, last } = daysOf(period);
  const from = parts(first);
  const to = parts(last);
  const other = (year: number) => year !== now.getFullYear();

  if (period.kind === 'week') return `Week of ${dateWords(first, other(from.year))}`;
  if (period.kind === 'month') return other(from.year) ? `${MONTHS[from.month - 1]} ${from.year}` : MONTHS[from.month - 1];
  if (first === last) return dateWords(first, other(from.year));
  if (from.year !== to.year) return `${dateWords(first, true)} to ${dateWords(last, true)}`;
  const start = from.month === to.month ? String(from.date) : dateWords(first, false);
  return `${start} to ${dateWords(last, other(to.year))}`;
}

/** The device's minutes east of UTC at noon on a day. */
export function offsetAtNoon(day: string): number {
  const { year, month, date } = parts(day);
  return -new Date(year, month - 1, date, 12).getTimezoneOffset();
}

/**
 * What to ask Hatch for: from the first day's midnight to the midnight after the
 * last. One offset reads the whole period, the first day's, so a clock change
 * inside it puts some day edges an hour out.
 */
export function queryOf(period: Period, offsetOf: (day: string) => number = offsetAtNoon): ReportQuery {
  const { first, last } = daysOf(period);
  const offsetMinutes = offsetOf(first);
  const midnight = (day: string) => new Date(utc(day) - offsetMinutes * 60_000).toISOString();
  return { from: midnight(first), to: midnight(addDays(last, 1)), offsetMinutes };
}

/** A week of the chart and its table, named by its Monday: `Week of 30 Nov`, its year said where it is not this one. */
export function weekWords(monday: string, now: Date): string {
  return `Week of ${dateWords(monday, parts(monday).year !== now.getFullYear())}`;
}

/** A day as it is named under its bars: `Mon 30`. */
export function shortDayWords(day: string): string {
  return `${WEEKDAYS[new Date(utc(day)).getUTCDay()]} ${parts(day).date}`;
}

/** A day as it is spoken, in full: `Tuesday 10 November`. Its year is said where it is not this one. */
export function spokenDayWords(day: string, now: Date): string {
  const { year, month, date } = parts(day);
  const words = `${WEEKDAY_NAMES[new Date(utc(day)).getUTCDay()]} ${date} ${MONTHS[month - 1]}`;
  return year === now.getFullYear() ? words : `${words} ${year}`;
}

/** A month named in full, with its year: `November 2026`. */
export function monthName(first: string): string {
  const { year, month } = parts(first);
  return `${MONTHS[month - 1]} ${year}`;
}
