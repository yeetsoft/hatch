/** What the report page says of a `ListReport`: the tiles, the rows beside the table and the lists under it. */
import type { ListReport } from '../keep/report';
import { periodBefore, pressedChoice, type Period } from './reportPeriod';
import { GONE } from './timeShares';
import { timeWords } from './timeWords';

export type Tile = { title: string; value: string; line: string | null };

/** A row with a bar: `share` is how much of the bar is filled, from 0 to 1. */
export type BarRow = { label: string; words: string; share: number };

/** What stands for the todos nobody is named on. */
export const NOBODY = 'Nobody named';

/** A name as the report says it: the reader's own is "You". Empty where nobody is named. */
export const askerWords = (name: string | null | undefined, ownerName: string | undefined): string =>
  !name ? '' : name === ownerName ? 'You' : name;

/** Whether the period was still going on when Hatch read it. */
export const isRunning = (report: Pick<ListReport, 'from' | 'to' | 'readAt'>): boolean => {
  const at = Date.parse(report.readAt);
  return Date.parse(report.from) <= at && at < Date.parse(report.to);
};

/** How came in stands against the week or month before: `6 more than last week`. */
export function comparedWords(period: Period, cameIn: number, before: number, now: Date): string | null {
  if (periodBefore(period) === null) return null;
  const unit = period.kind === 'week' ? 'week' : 'month';
  // Only this week's "before" is last week; an older one's is the week before it.
  const current = pressedChoice(period, now) === `this-${unit}`;
  const than = current ? `last ${unit}` : `the ${unit} before`;
  if (cameIn === before) return `Same as ${than}`;
  return `${Math.abs(cameIn - before)} ${cameIn > before ? 'more' : 'fewer'} than ${than}`;
}

function movedWords(start: number, end: number): string {
  if (end === start) return 'No change over the period';
  return `${end > start ? '+' : '−'}${Math.abs(end - start)} over the period`;
}

/** Each person's share of the time, where more than one kept some. */
function sharesWords(time: ListReport['time'], ownerName: string | undefined): string | null {
  const people = time.people.filter((person) => person.countedSeconds > 0);
  if (people.length < 2) return null;
  return people.map((person) => `${person.name == null ? GONE : askerWords(person.name, ownerName)} ${timeWords(person.countedSeconds)}`).join('\n');
}

export function tilesOf({
  report,
  before,
  period,
  now,
  ownerName,
}: {
  report: ListReport;
  before: ListReport | null;
  period: Period;
  now: Date;
  ownerName?: string;
}): Tile[] {
  const { totals, time } = report;
  const median = totals.medianSecondsToDone;
  return [
    { title: 'Came in', value: String(totals.cameIn), line: before && comparedWords(period, totals.cameIn, before.totals.cameIn, now) },
    { title: 'Went out', value: String(totals.done + totals.dropped), line: `${totals.done} done · ${totals.dropped} dropped` },
    { title: isRunning(report) ? 'Open now' : 'Open', value: String(totals.openAtEnd), line: movedWords(totals.openAtStart, totals.openAtEnd) },
    median == null
      ? { title: 'Median to done', value: '—', line: 'Nothing done' }
      : { title: 'Median to done', value: timeWords(median), line: 'from asked to done' },
    // None is "0": `timeWords` would call it under a minute.
    { title: 'Time', value: time.countedSeconds > 0 ? timeWords(time.countedSeconds) : '0', line: sharesWords(time, ownerName) },
    { title: 'Asked again', value: String(report.askedAgain), line: 'asked for more than once' },
  ];
}

const shareOf = (count: number, most: number): number => (most > 0 ? count / most : 0);

export function askerRows(report: Pick<ListReport, 'askedBy'>, ownerName: string | undefined): BarRow[] {
  const most = Math.max(0, ...report.askedBy.map((row) => row.cameIn));
  return report.askedBy.map((row) => ({
    label: askerWords(row.name, ownerName) || NOBODY,
    words: `${row.cameIn} in · ${row.done + row.dropped} out`,
    share: shareOf(row.cameIn, most),
  }));
}

export function sourceRows({ sources }: Pick<ListReport, 'sources'>): BarRow[] {
  const counts: [string, number][] = [
    ['Meetings', sources.meeting],
    ['Slack', sources.slack],
    ['Email', sources.email],
    ['Elsewhere', sources.other],
    ['Not said', sources.none],
  ];
  const most = Math.max(0, ...counts.map(([, count]) => count));
  return counts.map(([label, count]) => ({ label, words: String(count), share: shareOf(count, most) }));
}

/** The figures of "With engineering", each a number and what it counts. */
export function engineeringFigures(report: Pick<ListReport, 'sent' | 'shipped' | 'shelved' | 'cameBack'>): { value: number; words: string }[] {
  const { sent, shipped, shelved, cameBack } = report;
  return [
    { value: sent.length, words: sent.length === 1 ? 'ticket sent' : 'tickets sent' },
    { value: sent.filter((ticket) => ticket.landed).length, words: 'of those landed' },
    { value: shelved, words: 'shelved' },
    { value: cameBack, words: cameBack === 1 ? 'todo came back' : 'todos came back' },
    { value: shipped.length, words: 'shipped' },
  ];
}

/** Whether nothing happened in the period. Todos still open from before are not something happening. */
export function nothingIn({ totals, time, sent, shipped, shelved, cameBack, askedAgain }: ListReport): boolean {
  const counts = [totals.cameIn, totals.done, totals.dropped, time.countedSeconds, sent.length, shipped.length, shelved, cameBack, askedAgain];
  return counts.every((count) => count === 0);
}

/** When a todo still open is aged to: the period's end, or the read where the period runs on. */
export const agedAt = (report: Pick<ListReport, 'to' | 'readAt'>): Date => new Date(Math.min(Date.parse(report.to), Date.parse(report.readAt)));
