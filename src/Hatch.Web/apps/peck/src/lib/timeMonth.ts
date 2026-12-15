import type { RoundingStep, SessionsQuery, TimeSession } from '../keep/timeMonth';
import { dateWords, daysOf, periodOf, queryOf, thisMonth, type Period } from './reportPeriod';

/** The month the Time page shows: the one its address names, else this one. A week or a range in the address is no month. */
export function monthOf(search: string, now: Date): Period {
  const named = periodOf(search);
  return named !== null && named.kind === 'month' ? named : thisMonth(now);
}

/** Whether an address names a month: one that does not is given this month's, so a link copied from here keeps it. */
export const namesMonth = (search: string): boolean => periodOf(search)?.kind === 'month';

/**
 * What Hatch is asked for a month: its first and last day, and the offset that reads them. The offset is the one a
 * report of the month is read by, so the two pages agree on which day a moment is in.
 */
export function sessionsQuery(month: Period): SessionsQuery {
  const { first, last } = daysOf(month);
  return { from: first, to: last, offsetMinutes: queryOf(month).offsetMinutes };
}

/** The day a moment falls on, `2026-11-30`, read by an offset in minutes east of UTC. */
export function dayAt(at: number, offsetMinutes: number): string {
  return new Date(at + offsetMinutes * 60_000).toISOString().slice(0, 10);
}

/**
 * An ended session's length in hundredths of an hour: `hours` as Hatch rounded it, converted for drawing and
 * adding up. Peck applies no rounding of its own, so a total is always the sum of what is on screen. None
 * for a running session, which carries no `hours`.
 */
export function hundredths(session: Pick<TimeSession, 'hours'>): number {
  return session.hours === null ? 0 : Math.round(session.hours * 100);
}

/** Hundredths of an hour as a decimal to two places: `2.50`. */
export const hoursWords = (hundredthsOfAnHour: number): string => (hundredthsOfAnHour / 100).toFixed(2);

/** A session's exact length as `2:37`, minutes rounded down. */
export function exactWords(seconds: number): string {
  const minutes = Math.floor(seconds / 60);
  return `${Math.floor(minutes / 60)}:${String(minutes % 60).padStart(2, '0')}`;
}

/** Whether a session should show its exact length beside its rounded hours: rounding is on, and it moved the figure. */
export function roundedAwayFromExact(session: Pick<TimeSession, 'seconds' | 'hours'>, rounding: RoundingStep): boolean {
  return rounding !== 'none' && session.seconds !== null && session.hours !== null && Math.round(session.hours * 3600) !== session.seconds;
}

/** The hours of a month's ended sessions, in hundredths. A running session is in none. */
export const totalHundredths = (sessions: readonly TimeSession[]): number => sessions.reduce((sum, session) => sum + hundredths(session), 0);

export type TimeDay = { day: string; sessions: TimeSession[]; hundredths: number };

/**
 * Sessions by the day they started, read by `offsetMinutes`, the newest day first and the newest session first inside it.
 * A session that crosses midnight is under the day it started.
 */
export function groupByDay(sessions: readonly TimeSession[], offsetMinutes: number): TimeDay[] {
  const days = new Map<string, TimeSession[]>();
  for (const session of [...sessions].sort((a, b) => b.startedAt - a.startedAt)) {
    const day = dayAt(session.startedAt, offsetMinutes);
    days.set(day, [...(days.get(day) ?? []), session]);
  }
  return [...days.entries()]
    .sort(([a], [b]) => (a < b ? 1 : a > b ? -1 : 0))
    .map(([day, held]) => ({ day, sessions: held, hundredths: totalHundredths(held) }));
}

/** A note folds behind **Show more** past this many lines… */
export const FOLD_LINES = 6;
/** …or this many characters. */
export const FOLD_CHARACTERS = 400;

/** Whether a note is long enough to fold: more than six lines or more than 400 characters. */
export function isLong(text: string): boolean {
  return text.length > FOLD_CHARACTERS || text.split('\n').length > FOLD_LINES;
}

/** A short date, `1 Dec`, for a moment read by an offset: where a time stands in a day other than the one it is listed under. */
export function shortDate(at: number, offsetMinutes: number): string {
  return dateWords(dayAt(at, offsetMinutes), false);
}
