/* The two choices every section of the progress report reads - the period it
   covers and who it is written for - apart from the hook that holds them in
   the address. Nothing here touches React; the browser's store is reached only
   by the two stored-reader functions, and they never throw. */

import { dayAndMonth, longDay, reportDate, reportPeriod, reportRange, VIEW, type ReportPeriod } from './ambitionReport';
import { SCOPE, scopeSearch } from './scope';

/** The periods a report can cover: the last two weeks, the last four, each
    ambition's own span from the day it started, or - only where the address
    names two instants - exactly that period. */
export type Covering = '2w' | '4w' | 'start' | 'dates';

/** Who the report is written for. A wording, not a permission: anyone who can
    open the page can read either. */
export type Reader = 'client' | 'team';

/** The URL names the two choices are held under. */
export const COVERING = 'covering';
export const FOR = 'for';
/** The two instants an address may name a period by. */
export const FROM_DATE = 'from';
export const TO_DATE = 'to';

/** Where the reader's choice is remembered - namespaced, as the board's own
    `hatch.board.phone-view` is. */
export const READER_STORAGE_KEY = 'hatch.report.reader';

export const DEFAULT_COVERING: Covering = '2w';
export const DEFAULT_READER: Reader = 'client';

/** The two instants an address names a period by, in order. */
export interface ReportDates {
  from: Date;
  to: Date;
}

const DATE_ONLY = /^(\d{4})-(\d{2})-(\d{2})$/;
const INSTANT = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,7}))?)?(Z|[+-]\d{2}:\d{2})?$/;

/** An instant as the server reads one (`IssueMoment.TryParse`): `yyyy-MM-dd` is
    midnight UTC; `yyyy-MM-ddTHH:mm[:ss[.f]]` ends in `Z`, an offset, or nothing,
    which is UTC. Cut to the second. Anything else, and a day that is not on the
    calendar (30 February), is null. */
export function parseInstant(text: string | null): Date | null {
  const trimmed = text?.trim();
  if (!trimmed) return null;

  const only = DATE_ONLY.exec(trimmed);
  const full = only ? null : INSTANT.exec(trimmed);
  const match = only ?? full;
  if (!match) return null;

  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const [hour, minute, second] = full ? [Number(full[4]), Number(full[5]), Number(full[6] ?? 0)] : [0, 0, 0];
  if (hour > 23 || minute > 59 || second > 59) return null;

  let offset = 0;
  const zone = full?.[8];
  if (zone && zone !== 'Z') {
    const [h, m] = [Number(zone.slice(1, 3)), Number(zone.slice(4, 6))];
    if (h > 23 || m > 59) return null;
    offset = (zone[0] === '-' ? -1 : 1) * (h * 60 + m);
  }

  const at = new Date(Date.UTC(year, month - 1, day, hour, minute, second));
  if (at.getUTCFullYear() !== year || at.getUTCMonth() !== month - 1 || at.getUTCDate() !== day) return null;

  return new Date(at.getTime() - offset * 60_000);
}

/** The period the address names by two instants, or null: with one missing,
    either not an instant, or `to` before `from` it names none. Equal is a
    period. */
export function readDates(params: URLSearchParams): ReportDates | null {
  const from = parseInstant(params.get(FROM_DATE));
  const to = parseInstant(params.get(TO_DATE));

  return from !== null && to !== null && from <= to ? { from, to } : null;
}

/** The period the address names. Two instants beat `covering`; two weeks is the
    default and is what any value this page does not know reads as. */
export function readCovering(params: URLSearchParams): Covering {
  if (readDates(params) !== null) return 'dates';

  const value = params.get(COVERING);

  return value === '4w' || value === 'start' ? value : DEFAULT_COVERING;
}

/** A copy of `params` naming `covering`: no `covering` at all for two weeks,
    which is the default and so writes nothing. A choice takes `from` and `to`
    out of the address. Every other param is kept; the input is never mutated. */
export function withCovering(params: URLSearchParams, covering: Covering): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete(FROM_DATE);
  next.delete(TO_DATE);

  if (covering === DEFAULT_COVERING) next.delete(COVERING);
  else if (covering !== 'dates') next.set(COVERING, covering);

  return next;
}

const isReader = (value: unknown): value is Reader => value === 'client' || value === 'team';

/** Who the report is written for: the address's `for` where it names one, else
    what this browser remembers (`stored`), else Client. A `for` this page does
    not know reads the same as none. */
export function readReader(params: URLSearchParams, stored: Reader | null): Reader {
  const value = params.get(FOR);

  if (isReader(value)) return value;

  return stored ?? DEFAULT_READER;
}

/** A copy of `params` naming `reader`. Always written, Client too: a link has
    to open the same report whatever the other browser remembers. */
export function withReader(params: URLSearchParams, reader: Reader): URLSearchParams {
  const next = new URLSearchParams(params);
  next.set(FOR, reader);

  return next;
}

/** The remembered reader, or none - for a store that is empty, holds some other
    word, or throws, as it does in a partitioned or locked-down context. */
export function readStoredReader(): Reader | null {
  try {
    const value = window.localStorage.getItem(READER_STORAGE_KEY);

    return isReader(value) ? value : null;
  } catch {
    return null;
  }
}

/** Remembers the choice. A store that cannot be written is not worth
    surfacing: the choice still holds in the address. */
export function writeStoredReader(reader: Reader): void {
  try {
    window.localStorage.setItem(READER_STORAGE_KEY, reader);
  } catch {
    /* See above. */
  }
}

/** The first whole day of a period and its last, as the reader's own midnights.
    The last is the day `to` falls on, `offsetMinutes` east of UTC. The first is
    the day `from` falls on where `from` is in that day's first hour, else the
    next day - the hour absorbs a clock change, which would otherwise turn the
    usual two weeks into 13 days. Where no whole day comes before the last, the
    period is the last day alone. The server cuts days the same way. */
export function wholeDays(from: Date, to: Date, offsetMinutes: number): ReportPeriod {
  const shifted = (at: Date) => new Date(at.getTime() + offsetMinutes * 60_000);
  const [lastOn, fromOn] = [shifted(to), shifted(from)];

  const last = new Date(lastOn.getUTCFullYear(), lastOn.getUTCMonth(), lastOn.getUTCDate());
  const sinceMidnight = fromOn.getUTCHours() * 3600 + fromOn.getUTCMinutes() * 60 + fromOn.getUTCSeconds();
  const first = new Date(
    fromOn.getUTCFullYear(),
    fromOn.getUTCMonth(),
    fromOn.getUTCDate() + (sinceMidnight <= 3600 ? 0 : 1),
  );

  return { from: first > last ? last : first, to: last };
}

/** The days a choice covers, both ends at the reader's own midnight. `to` is
    today, or for a named period the day it ends in. `from` is null for "since
    each ambition started": each ambition has its own start, so there is no one
    day to name. The two- and four-week periods are today and the 13, or 27, days
    before it. */
export function coveringPeriod(
  now: Date,
  covering: Covering,
  dates: ReportDates | null = null,
): { from: Date | null; to: Date } {
  const [year, month, day] = [now.getFullYear(), now.getMonth(), now.getDate()];
  const to = new Date(year, month, day);

  if (covering === 'dates' && dates !== null) return wholeDays(dates.from, dates.to, -now.getTimezoneOffset());
  if (covering === 'start') return { from: null, to };
  if (covering === '4w') return { from: new Date(year, month, day - 27), to };

  return reportPeriod(now);
}

/** What the report read is asked with: `from` is an instant or `start`, `to` an
    instant or null, which leaves it to the server's clock. */
export function coveringRange(
  period: { from: Date | null },
  covering: Covering,
  dates: ReportDates | null,
): { from: string; to: string | null } {
  if (covering === 'dates' && dates !== null) return { from: dates.from.toISOString(), to: dates.to.toISOString() };

  return { from: period.from?.toISOString() ?? 'start', to: null };
}

/** How many calendar days a period covers, both ends included. */
export function periodDays({ from, to }: ReportPeriod): number {
  const utc = (d: Date) => Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());

  return Math.round((utc(to) - utc(from)) / 86_400_000) + 1;
}

/** What a section says after "what changed", from the days a period holds: "in
    this week", "in these two weeks", "in these four weeks", "on 29 January" for
    one day, and for any other "from 2 to 15 January", "from 23 November to 6
    December". A year is said on the first day only where it is not the last
    day's, and never on the last. Where there is no one start, "since each
    ambition started". The server makes the same words (`AmbitionReport.PeriodWords`). */
export function coveringWords(period: { from: Date | null; to: Date }): string {
  if (period.from === null) return 'since each ambition started';

  const { from, to } = period as ReportPeriod;
  const days = periodDays({ from, to });

  if (days === 1) return `on ${dayAndMonth(to)}`;
  if (days === 7) return 'in this week';
  if (days === 14) return 'in these two weeks';
  if (days === 28) return 'in these four weeks';

  const sameYear = from.getFullYear() === to.getFullYear();
  const start = !sameYear ? reportDate(from) : from.getMonth() === to.getMonth() ? String(from.getDate()) : dayAndMonth(from);

  return `from ${start} to ${dayAndMonth(to)}`;
}

/** A named period as the Covering choice carries it: "2 – 15 January", or "29
    January" for one day, with a year only on an end that is not in `now`'s year. */
export function periodName({ from, to }: ReportPeriod, now: Date): string {
  if (periodDays({ from, to }) === 1) return longDay(to, now);

  const [lastYear, thisYear] = [to.getFullYear(), now.getFullYear()];
  if (from.getFullYear() !== lastYear) return `${longDay(from, now)} – ${longDay(to, now)}`;

  const start = from.getMonth() === to.getMonth() ? String(from.getDate()) : dayAndMonth(from);

  return `${start} – ${lastYear === thisYear ? dayAndMonth(to) : reportDate(to)}`;
}

/** The masthead's period line: "Covering 16 – 29 November 2026", or where there
    is no one start, "Covering each ambition since it started". */
export function coveringMasthead(period: { from: Date | null; to: Date }): string {
  if (period.from === null) return 'Covering each ambition since it started';

  return `Covering ${reportRange(period as ReportPeriod)}`;
}

/** The line under the toolbar where the period ended before today. A capability's
    state is read live (HA-2869), so most of the sheet is as it stands today; the
    likely finish, what was delivered, what landed and why the scope moved are as
    of the period's end. The spend is the team's alone. */
export function pastPeriodLine(reader: Reader): string {
  const today = reader === 'team' ? "the spend and the team's note" : "the team's note";

  return (
    'This report covers a past period. The ambitions listed, the capability counts, the open epics, ' +
    `each stage, what comes next and ${today} are as they stand today. The likely finish, what was delivered, ` +
    'what landed and why the scope moved are as they were in the period.'
  );
}

/** An instant as an address carries it: `2027-01-15T09:00:00Z`. */
const instantText = (at: Date): string => at.toISOString().replace(/\.\d+Z$/, 'Z');

/** The address that opens this report for anyone: `base` (an origin and a path)
    with `view=report`, `covering`, `for` and the scope all written out - the
    defaults too - so what the other browser remembers does not change it. Every
    other param of `params` is kept; the input is never mutated. */
export function reportLink(
  base: string,
  params: URLSearchParams,
  covering: Covering,
  reader: Reader,
  scopeKeys: string[],
  dates: ReportDates | null = null,
): string {
  const next = new URLSearchParams(params);
  next.set(VIEW, 'report');

  /* A named period is written by its two instants, to the second, in place of
     `covering`: that is the link that opens this period for anyone, any day. */
  if (covering === 'dates' && dates !== null) {
    next.delete(COVERING);
    next.set(FROM_DATE, instantText(dates.from));
    next.set(TO_DATE, instantText(dates.to));
  } else {
    next.delete(FROM_DATE);
    next.delete(TO_DATE);
    next.set(COVERING, covering === 'dates' ? DEFAULT_COVERING : covering);
  }

  next.set(FOR, reader);

  if (scopeKeys.length > 0) next.set(SCOPE, scopeKeys.join(','));
  else next.delete(SCOPE);

  return `${base}${scopeSearch(next)}`;
}
