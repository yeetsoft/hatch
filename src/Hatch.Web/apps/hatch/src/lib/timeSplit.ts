/* The time split's maths and every sentence it says, apart from the page - the
   same split lib/wipReport.ts and lib/rework.ts make from theirs: this app has
   no DOM test setup, so what can be wrong lives in a function with a test
   beside it.

   A bar is one row's time, cut into one segment per reason, in `REASONS`
   order. Widths are in whatever unit the caller draws in. */

import type { IssueType, TimeSplit, TimeSplitRow, TimeSplitTicket } from '../types';
import { ISSUE_TYPES } from '../types';
import { formatSpan } from './cardAge';

/** Every reason a ticket's time can go to, in the order the server answers
    them and the bar draws them. */
export const REASONS = ['agent', 'person', 'dependency', 'wip', 'build', 'train', 'runner'] as const;

export type Reason = (typeof REASONS)[number];

const WORDS: Record<Reason, string> = {
  agent: 'An agent working',
  person: 'Waiting on a person',
  dependency: 'Held by a dependency or a date',
  wip: 'Held by the WIP limit',
  build: 'Waiting on a build',
  train: 'Waiting on the merge train',
  runner: 'Waiting for a runner',
};

/** A reason in a sentence. */
export function reasonWords(reason: Reason): string {
  return WORDS[reason];
}

/** What a bar shows: each reason's share of the time, or the median hours a
    ticket spent on it. */
export type Measure = 'share' | 'median';

/** The URL's names for the choices the page keeps in its address. */
export const MEASURE = 'measure';
export const TYPE = 'type';
export const TICKET = 'ticket';

/** The measure the URL names: `median`, or `share` for anything else. */
export function resolveMeasure(params: URLSearchParams): Measure {
  return params.get(MEASURE) === 'median' ? 'median' : 'share';
}

/** The board type the URL names, or null for every type. */
export function resolveType(params: URLSearchParams): IssueType | null {
  const given = params.get(TYPE);

  return ISSUE_TYPES.find((type) => type === given) ?? null;
}

/** A copy of `params` with the measure set; `share`, the default, writes
    nothing. Every other param is kept; the input is never mutated. */
export function withMeasure(params: URLSearchParams, measure: Measure): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete(MEASURE);
  if (measure === 'median') next.set(MEASURE, measure);

  return next;
}

/** A copy of `params` with the type set; null, every type, writes nothing. */
export function withType(params: URLSearchParams, type: IssueType | null): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete(TYPE);
  if (type !== null) next.set(TYPE, type);

  return next;
}

/** A copy of `params` with the chosen ticket set; null, none, writes nothing. */
export function withTicket(params: URLSearchParams, key: string | null): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete(TICKET);
  if (key !== null && key !== '') next.set(TICKET, key);

  return next;
}

/** One drawn piece of a bar. `label` is true where it is wide enough to carry
    its own value. */
export interface BarSegment {
  reason: Reason;
  x: number;
  width: number;
  value: number;
  label: boolean;
}

const round = (n: number): number => Math.round(n * 100) / 100;

/** `values`, in `REASONS` order, laid across `width`. A zero value gives no
    segment. Widths are proportional and rounded to two places; the last drawn
    segment takes the remainder, so they add up to `width` exactly. Each `x` is
    the sum of the widths before it. A bar of all zeros has no segments. */
export function barSegments(values: number[], width: number, minLabel: number): BarSegment[] {
  const drawn = REASONS.map((reason, index) => ({ reason, value: values[index] ?? 0 })).filter(({ value }) => value > 0);
  const total = drawn.reduce((sum, { value }) => sum + value, 0);
  if (total <= 0) return [];

  const segments: BarSegment[] = [];
  let x = 0;
  drawn.forEach(({ reason, value }, index) => {
    const last = index === drawn.length - 1;
    const w = last ? round(width - x) : round((value / total) * width);
    segments.push({ reason, x, width: w, value, label: w >= minLabel });
    x = round(x + w);
  });

  return segments;
}

/** A row's values in `REASONS` order: each reason's share, or its median hours
    where there are none. */
export function rowValues(row: TimeSplitRow, measure: Measure): number[] {
  return REASONS.map((reason) => {
    const found = row.reasons.find((r) => r.reason === reason);
    if (found === undefined) return 0;

    return measure === 'share' ? found.share : (found.medianHours ?? 0);
  });
}

/** A ticket's seconds in `REASONS` order, a reason it has none of as 0. */
export function ticketValues(ticket: Pick<TimeSplitTicket, 'seconds'>): number[] {
  return REASONS.map((reason) => ticket.seconds[reason] ?? 0);
}

/** The reason a ticket spent most seconds on, the earlier in `REASONS` on a tie. */
export function topReason(ticket: Pick<TimeSplitTicket, 'seconds'>): Reason {
  const values = ticketValues(ticket);
  let best = 0;
  values.forEach((value, index) => {
    if (value > values[best]) best = index;
  });

  return REASONS[best];
}

/** The seconds a ticket took: its reasons added up, which is the time from its
    start to its finish less the time it was parked. */
const spanOf = (ticket: Pick<TimeSplitTicket, 'seconds'>): number => ticketValues(ticket).reduce((sum, s) => sum + s, 0);

/** The tickets that took longest first, then by key. A copy: `tickets` is
    never mutated. */
export function longestFirst(tickets: TimeSplitTicket[]): TimeSplitTicket[] {
  return [...tickets].sort((a, b) => spanOf(b) - spanOf(a) || a.key.localeCompare(b.key));
}

/** A share as a whole percent, `<1%` for one above nothing and under half a percent. */
export function shareWords(share: number): string {
  if (share > 0 && share < 0.005) return '<1%';

  return `${Math.round(share * 100)}%`;
}

/** Hours to one place, `<0.1 h` for some above nothing and under a twentieth. */
export function hoursWords(hours: number): string {
  if (hours > 0 && hours < 0.05) return '<0.1 h';

  return `${hours.toFixed(1)} h`;
}

/** How long a ticket took, first section column to first terminal one, less the
    time it was parked. */
export function spanWords(ticket: Pick<TimeSplitTicket, 'seconds'>): string {
  return formatSpan(spanOf(ticket));
}

/** What the page says when no ticket finished. */
export const emptyWords = (): string => 'No ticket finished in this window.';

/** Whether the answer counts no ticket at all. */
export function isEmpty(answer: Pick<TimeSplit, 'board'>): boolean {
  return answer.board.tickets === 0;
}

/** The hover card's lines for one reason of a project's or the board's row:
    what it is, the hours in all, its share, and the median ticket's hours -
    left out where the row has none. */
export function segmentLines(row: TimeSplitRow, reason: Reason): string[] {
  const found = row.reasons.find((r) => r.reason === reason);
  const lines = [reasonWords(reason), `${hoursWords(found?.totalHours ?? 0)} in all`, `${shareWords(found?.share ?? 0)} of the time`];
  if (found?.medianHours !== null && found?.medianHours !== undefined) {
    lines.push(`Median ticket: ${hoursWords(found.medianHours)}`);
  }

  return lines;
}

/** The hover card's lines for one reason of a chosen ticket's own bar: what it
    is, its hours, and its share of the ticket's span. `seconds` is that
    ticket's values in `REASONS` order. */
export function ticketSegmentLines(seconds: number[], reason: Reason): string[] {
  const own = seconds[REASONS.indexOf(reason)] ?? 0;
  const total = seconds.reduce((sum, s) => sum + s, 0);

  return [reasonWords(reason), hoursWords(own / 3600), `${shareWords(total > 0 ? own / total : 0)} of the time`];
}
