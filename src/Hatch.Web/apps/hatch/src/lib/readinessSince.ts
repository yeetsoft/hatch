/* What moved on the Readiness page: which instant the chosen "Since" asks from,
   and the words for an area that rose or fell. Plain functions, so they are
   tested without a DOM. */

import { dayOf, dayStart, dayWords } from './ambitionLanes';
import { sinceToSend } from './ambitionVisit';
import type { HeldVisit } from './ambitionVisit';
import type { LeadPart } from './readiness';
import type { ReadinessArea } from '../types';

const DAY_MS = 86_400_000;

/** What the reader chose to read from: the last visit, a number of days back, a day of their own, or an instant a link
    gave (kept as written, since the server is sent the person's own text). */
export type SinceChoice =
  | { kind: 'visit' }
  | { kind: 'days'; days: 7 | 30 }
  | { kind: 'date'; day: string }
  | { kind: 'instant'; at: string };

/** What the press reads with no choice made. */
export const SINCE_VISIT_LABEL = 'Since you last looked';

/** The `since` to send for a choice. The last visit sends none until a read has been held, which leaves the server to
    find it. A day is read from the reader's midnight. */
export function sinceFor(choice: SinceChoice, held: HeldVisit | null, now: Date, offsetMinutes: number): string | undefined {
  if (choice.kind === 'days') return new Date(now.getTime() - choice.days * DAY_MS).toISOString();
  if (choice.kind === 'instant') return choice.at;
  if (choice.kind === 'date') return new Date(dayStart(choice.day, offsetMinutes)).toISOString();
  return sinceToSend(held);
}

/** An ISO 8601 instant with a time and a zone: a bare date, or a time with no `Z` or offset, is not one. */
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$/;

/** The choice an address makes with `since=<instant>`, or null where it carries none or carries something that is not
    an instant. A `+` in a query reads as a space, so an offset east of UTC must be written `%2B`, or sent as `Z`. */
export function sinceInAddress(params: URLSearchParams): SinceChoice | null {
  const at = params.get('since');
  if (at === null || !INSTANT.test(at) || !Number.isFinite(Date.parse(at))) return null;

  return { kind: 'instant', at };
}

/** A copy of `params` with `since` taken out. Every other param is kept; the input is never mutated. */
export function withoutSince(params: URLSearchParams): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete('since');

  return next;
}

/** An instant's day as the page says it: `7 Dec`, with the year where it is not today's. */
export const dayOfInstant = (at: string, now: Date, offsetMinutes: number): string =>
  dayWords(dayOf(Date.parse(at), offsetMinutes), dayOf(now.getTime(), offsetMinutes));

/** A note's byline as the row draws it: `ada, 13 Dec:`, the year added where it is not this one's. Null where the area
    has no note to sign (a note with no writer or no day is read as having none). */
export function noteByline(
  area: Pick<ReadinessArea, 'note' | 'noteBy' | 'noteAt'>,
  now: Date,
  offsetMinutes: number,
): string | null {
  if (area.note === null || area.noteBy === null || area.noteAt === null) return null;
  return `${area.noteBy}, ${dayOfInstant(area.noteAt, now, offsetMinutes)}:`;
}

/** The day the read's `since` falls on, as the head says it: `7 Dec`. */
export const sinceDay = (since: string, now: Date, offsetMinutes: number): string => dayOfInstant(since, now, offsetMinutes);

/** The column head, and the control's own words: `Since 7 Dec`. */
export const sinceHead = (since: string, now: Date, offsetMinutes: number): string =>
  `Since ${sinceDay(since, now, offsetMinutes)}`;

/** The press's own words: the head's date once a choice is made, or the visit label with none. */
export const sincePressLabel = (choice: SinceChoice, headLabel: string): string =>
  choice.kind === 'visit' ? SINCE_VISIT_LABEL : headLabel;

/** An area that rose or fell: which way, from what level, and the day. */
export interface Movement {
  direction: 'up' | 'down';
  from: number;
  day: string;
}

/** How an area moved since the read's instant, or null where it did not, and for a heading. */
export function movementOf(
  area: Pick<ReadinessArea, 'level' | 'levelThen' | 'movedAt'>,
  now: Date,
  offsetMinutes: number,
): Movement | null {
  const { level, levelThen, movedAt } = area;
  if (level === null || levelThen === null || movedAt === null || level === levelThen) return null;

  return {
    direction: level > levelThen ? 'up' : 'down',
    from: levelThen,
    day: dayOfInstant(movedAt, now, offsetMinutes),
  };
}

/** What a screen reader hears for a moved row: *rose from 4 on 11 Dec*. */
export const movementLabel = (m: Movement): string =>
  `${m.direction === 'up' ? 'rose' : 'fell'} from ${m.from} on ${m.day}`;

/** How many areas moved up, and how many fell. */
export function movedCounts(areas: readonly ReadinessArea[]): { up: number; down: number } {
  const counts = { up: 0, down: 0 };
  for (const area of areas) {
    const moved = movementOf(area, new Date(0), 0);
    if (moved) counts[moved.direction] += 1;
  }
  return counts;
}

/** The lead line's part for what moved: *2 moved up and 1 fell since 7 Dec*. A count of nothing is left out, and with
    nothing moved either way the whole part is. */
export function movedPart(
  areas: readonly ReadinessArea[],
  since: string,
  now: Date,
  offsetMinutes: number,
): LeadPart[] | null {
  const { up, down } = movedCounts(areas);
  const words = [up > 0 ? `${up} moved up` : null, down > 0 ? `${down} fell` : null].filter(Boolean);
  if (words.length === 0) return null;

  return [{ text: `${words.join(' and ')} since ${dayOfInstant(since, now, offsetMinutes)}` }];
}
