/* The report's lanes, apart from the component that draws them: this app has no
   DOM test setup, so what can be wrong lives in a function with a test beside
   it. Nothing here touches React or the DOM.

   One axis serves every lane, and a day on it is the reader's: the server cut
   `deliveries` and `finishedOn` at the offset the page sent, so the axis, the
   month marks and the marks on a lane are cut at the same one. Every x is a
   percent of the lane, as lib/timeline.ts has it. */

import { shortDay } from './ambitionReport';
import type { Reader } from './reportSettings';
import { monthStarts, todayX, xOf, type Scale } from './timeline';
import type { AmbitionProgress, AmbitionReportRow } from '../types';

const MINUTE_MS = 60_000;
const DAY_MS = 86_400_000;

/** The heading over the lanes. */
export const LANES_HEADING = 'Where each ambition stands';

/** What the legend names, in the order it names it. */
export const LEGEND = [
  { mark: 'run', words: 'The run so far' },
  { mark: 'epic', words: 'An open epic' },
  { mark: 'dot', words: 'A day capabilities were delivered' },
  { mark: 'today', words: 'Today' },
  { mark: 'likely', words: 'The likely finish' },
  { mark: 'was', words: 'Where it stood at the start of the period' },
] as const;

/** How far the axis runs before the earliest start, and past today or the
    latest range drawn. */
export const MARGIN_DAYS = 7;

/** The furthest the axis runs past today, however late a range falls: 26 weeks. */
export const CAP_DAYS = 182;

/** A dot's width in px, `--sp-6`, and the room left between two. Two dots whose
    middles are closer than this would touch, and are drawn as one. */
export const DOT_ROOM_PX = 26;

/** The room a month's name takes, in px: "Jan 2027" at the label size. */
export const MONTH_ROOM_PX = 64;

/** The room "Finished 12 Jan" takes after a bar, in px, the gap before it
    included. */
export const FINISHED_ROOM_PX = 140;

/** A distance in px as a percent of a lane `width` px wide. */
export const inUnits = (px: number, width: number): number => (width > 0 ? (px / width) * 100 : 100);

/** The reader's day an instant falls on, `YYYY-MM-DD`. */
export function dayOf(at: number, offsetMinutes: number): string {
  return new Date(at + offsetMinutes * MINUTE_MS).toISOString().slice(0, 10);
}

/** The instant a reader's day begins. */
export function dayStart(day: string, offsetMinutes: number): number {
  return Date.parse(`${day}T00:00:00Z`) - offsetMinutes * MINUTE_MS;
}

/** How many days `to` is after `from`. */
const daysBetween = (from: string, to: string): number => Math.round((dayStart(to, 0) - dayStart(from, 0)) / DAY_MS);

/** A `YYYY-MM-DD` day as the runtime's own date, for the words made from it. */
export function localDay(day: string): Date {
  const [year, month, date] = day.split('-').map(Number);

  return new Date(year, month - 1, date);
}

/** A day as the lanes say it: "12 Jan", with the year where it is not today's. */
export function dayWords(day: string, today: string): string {
  return shortDay(localDay(day), localDay(today));
}

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

type Likely = NonNullable<AmbitionProgress['now']['likely']>;

/** The ranges a lane draws: where the ambition is likely to finish, and where
    that stood at the start of the period. A finished ambition draws neither, and
    nor does one whose every capability holds. */
export function drawnRanges({ progress, finishedOn }: AmbitionReportRow): {
  likely: Likely | null;
  was: Likely | null;
} {
  if (finishedOn !== null || progress.now.reason === 'complete') return { likely: null, was: null };

  return { likely: progress.now.likely, was: progress.atStart.likely };
}

/**
 * The one axis every lane is drawn on: from the reader's midnight a week before
 * the earliest start, to the end of the seventh day after today, or after the
 * last day of any range drawn - never further than 26 weeks past today. With no
 * ambition started it runs from two weeks back, so today still has somewhere to
 * sit.
 */
export function laneAxis(rows: readonly AmbitionReportRow[], now: Date, offsetMinutes: number): Scale {
  const today = dayStart(dayOf(now.getTime(), offsetMinutes), offsetMinutes);
  const starts = rows.flatMap(({ progress }) =>
    progress.startedAt === null ? [] : [dayStart(dayOf(Date.parse(progress.startedAt), offsetMinutes), offsetMinutes)],
  );
  const first = starts.length > 0 ? Math.min(...starts) : today - MARGIN_DAYS * DAY_MS;

  /* The end of the seventh day after the one that begins at `day`. */
  const weekAfter = (day: number) => day + (MARGIN_DAYS + 1) * DAY_MS;
  const ends = rows.flatMap((row) =>
    Object.values(drawnRanges(row)).flatMap((range) =>
      range === null ? [] : [weekAfter(dayStart(dayOf(Date.parse(range.to), offsetMinutes), offsetMinutes))],
    ),
  );
  const last = Math.min(Math.max(weekAfter(today), ...ends), today + (CAP_DAYS + 1) * DAY_MS);

  return { from: first - MARGIN_DAYS * DAY_MS, to: last };
}

/** Where a day's mark sits: the middle of the reader's day, and for today never
    past now, so nothing stands to the right of the today line. A day before the
    axis begins sits at its left edge. */
export function dayX(scale: Scale, day: string, now: Date, offsetMinutes: number): number {
  return xOf(scale, Math.min(dayStart(day, offsetMinutes) + DAY_MS / 2, now.getTime()));
}

/** Where today's line stands. The axis always runs past now. */
export const nowX = (scale: Scale, now: Date): number => todayX(scale, now) ?? xOf(scale, now.getTime());

export interface MonthMark {
  x: number;
  label: string;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'] as const;

/** Every how many months one is named, where naming each would run them
    together. Each divides the next one up, or a year, so the same months are
    named year after year. */
const MONTH_STEPS = [1, 2, 3, 6, 12, 24, 60, 120];

/**
 * The months along the top, each where its 1st falls at the reader's offset.
 *
 * `minGap` is the room a name takes, in the lane's own units: months are thinned
 * until two names are at least that far apart, and a 1st too close to the right
 * edge for its name is left unnamed. The month the axis opens in is named at the
 * left edge where there is room before the first one. An axis that crosses a
 * year says the year on its first name and on each January.
 */
export function laneMonths(scale: Scale, offsetMinutes: number, minGap: number): MonthMark[] {
  const [fromYear, fromMonth] = dayOf(scale.from, offsetMinutes).split('-').map(Number);
  const toYear = Number(dayOf(scale.to - 1, offsetMinutes).slice(0, 4));

  const monthUnits = (30 * DAY_MS * 100) / (scale.to - scale.from);
  const step = MONTH_STEPS.find((s) => s * monthUnits >= minGap) ?? MONTH_STEPS[MONTH_STEPS.length - 1];

  const marks = monthStarts(scale, offsetMinutes).filter(
    (m) => (m.year * 12 + m.month) % step === 0 && m.x <= 100 - minGap / 2,
  );
  if (marks.length === 0 || marks[0].x >= minGap) marks.unshift({ x: 0, year: fromYear, month: fromMonth - 1 });

  return marks.map(({ x, year, month }, i) => ({
    x,
    label: fromYear !== toYear && (i === 0 || month === 0) ? `${MONTHS[month]} ${year}` : MONTHS[month],
  }));
}

/** The pale bar of one lane: where it runs, and what its tooltip says. */
export interface RunBar {
  x: number;
  width: number;
  words: string;
}

/** The run so far, from the instant the ambition started to now, or to the day
    it finished. Null where it has no start to run from. */
export function runBar(row: AmbitionReportRow, scale: Scale, now: Date, offsetMinutes: number): RunBar | null {
  const { startedAt } = row.progress;
  if (startedAt === null) return null;

  const today = dayOf(now.getTime(), offsetMinutes);
  const started = dayOf(Date.parse(startedAt), offsetMinutes);
  const x = xOf(scale, startedAt);
  const end = row.finishedOn === null ? nowX(scale, now) : dayX(scale, row.finishedOn, now, offsetMinutes);

  let words: string;
  if (row.finishedOn !== null) {
    const days = Math.max(0, daysBetween(started, row.finishedOn));
    words = `Started ${dayWords(started, today)}, finished ${dayWords(row.finishedOn, today)}, ${plural(days, 'day', 'days')}`;
  } else {
    const days = daysBetween(started, today);
    const ran = days > 0 ? `${plural(days, 'day', 'days')} so far` : 'today';
    words = `Started ${dayWords(started, today)}, ${ran}`;
  }

  return { x, width: Math.max(0, end - x), words };
}

/** Where the finishing day is written: just after `end`, where the lane's marks
    stop. Where it would run across today's line there, it goes after the line
    instead, which stays whole. */
export const finishedX = (end: number, today: number, room: number): number => (today - end < room ? today : end);

/** "Finished 12 Jan", for an ambition that has, and null for one under way. */
export function finishedWords(row: AmbitionReportRow, now: Date, offsetMinutes: number): string | null {
  return row.finishedOn === null
    ? null
    : `Finished ${dayWords(row.finishedOn, dayOf(now.getTime(), offsetMinutes))}`;
}

export const holdsVerb = (holds: number, reader: Reader): string =>
  reader === 'client' ? 'delivered' : holds === 1 ? 'holds' : 'hold';

/** "7 of 9 delivered", or "7 of 9 hold" for the team. */
export function countWords(row: AmbitionReportRow, reader: Reader): string {
  const { holds, total } = row.capabilities;

  return `${holds} of ${total} ${holdsVerb(holds, reader)}`;
}

/** A lane as a screen reader hears it: the title, how many capabilities are
    delivered, the day it started and on how many days capabilities were. */
export function laneSentence(row: AmbitionReportRow, reader: Reader, now: Date, offsetMinutes: number): string {
  const { progress, capabilities } = row;
  const today = dayOf(now.getTime(), offsetMinutes);
  const name = reader === 'team' ? `${progress.title} (${progress.key})` : progress.title;
  const noun = capabilities.total === 1 ? 'capability' : 'capabilities';
  const count = `${capabilities.holds} of ${capabilities.total} ${noun} ${holdsVerb(capabilities.holds, reader)}`;

  const started =
    progress.startedAt === null
      ? 'No start is recorded'
      : `Started ${dayWords(dayOf(Date.parse(progress.startedAt), offsetMinutes), today)}`;
  const finished = row.finishedOn === null ? '' : `, finished ${dayWords(row.finishedOn, today)}`;

  const days = `Capabilities were delivered on ${plural(progress.deliveries.length, 'day', 'days')}`;

  return `${name}. ${count}. ${started}${finished}. ${days}.`;
}

type Delivery = AmbitionProgress['deliveries'][number];

/** One green dot: a day capabilities were delivered, or several whose dots
    would have overlapped. */
export interface LaneDot {
  x: number;
  /** How many capabilities, over every day in it. */
  count: number;
  /** Its days, first first. */
  days: Delivery[];
}

interface Cluster {
  first: number;
  last: number;
  days: Delivery[];
}

const middle = (c: Cluster): number => (c.first + c.last) / 2;

/**
 * The dots of one lane, first day first. Two whose middles are closer than
 * `minGap` are drawn as one, halfway between its first and last day, holding the
 * sum - and one so merged is measured again against the dot before it, so no two
 * drawn dots are ever closer than `minGap`.
 */
export function laneDots(
  deliveries: readonly Delivery[],
  scale: Scale,
  now: Date,
  offsetMinutes: number,
  minGap: number,
): LaneDot[] {
  const clusters: Cluster[] = [];

  for (const delivery of [...deliveries].sort((a, b) => a.day.localeCompare(b.day))) {
    const x = dayX(scale, delivery.day, now, offsetMinutes);
    clusters.push({ first: x, last: x, days: [delivery] });

    while (clusters.length > 1) {
      const [before, after] = clusters.slice(-2);
      if (middle(after) - middle(before) >= minGap) break;

      clusters.splice(-2, 2, { first: before.first, last: after.last, days: [...before.days, ...after.days] });
    }
  }

  return clusters.map((c) => ({
    x: middle(c),
    count: c.days.reduce((sum, day) => sum + day.count, 0),
    days: c.days,
  }));
}

/** A dot's own name: how many, and on which day or days. */
export function dotName(dot: LaneDot, now: Date, offsetMinutes: number): string {
  const today = dayOf(now.getTime(), offsetMinutes);
  const count = plural(dot.count, 'capability', 'capabilities');
  const first = dayWords(dot.days[0].day, today);

  if (dot.days.length === 1) return `${count} delivered on ${first}`;

  const last = dayWords(dot.days[dot.days.length - 1].day, today);

  return `${count} delivered on ${dot.days.length} days, ${first} to ${last}`;
}

/** One day inside a dot's tooltip. */
export interface TipDay {
  day: string;
  /** What was delivered: each by its statement, and its written name where it has one. */
  capabilities: { id: number; name: string | null; statement: string }[];
  /** The epics that landed that day, by title; `key` is the team's alone. */
  landed: { id: string; title: string; key: string | null }[];
}

/** A dot's tooltip. One day is headed by the day; several are headed by the sum
    and each says its own day. */
export function dotTip(
  dot: LaneDot,
  reader: Reader,
  now: Date,
  offsetMinutes: number,
): { heading: string; days: TipDay[] } {
  const today = dayOf(now.getTime(), offsetMinutes);
  const days = dot.days.map((delivery) => ({
    day: dayWords(delivery.day, today),
    capabilities: delivery.capabilities.map(({ id, name, statement }) => ({ id, name, statement })),
    landed: delivery.landed.map(({ key, title }) => ({ id: key, title, key: reader === 'team' ? key : null })),
  }));

  return {
    heading: days.length === 1 ? days[0].day : `${dot.count} delivered on ${days.length} days`,
    days,
  };
}
