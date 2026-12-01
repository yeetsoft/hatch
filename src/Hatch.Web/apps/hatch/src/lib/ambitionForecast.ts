/* What a lane says about when its ambition is likely to finish, apart from the
   component that draws it. Nothing here touches React or the DOM.

   The report's read works the range out, as two instants: this cuts it into the
   reader's days, words it, and places it on the lanes' axis. Every x is a
   percent of the lane, as lib/ambitionLanes has it. */

import { countWords, dayOf, dayStart, drawnRanges, finishedWords, localDay, nowX } from './ambitionLanes';
import { longDay, shortDay } from './ambitionReport';
import type { Reader } from './reportSettings';
import { xOf, type Scale } from './timeline';
import type { AmbitionProgress, AmbitionProgressNow, AmbitionReportRow } from '../types';

const HOUR_MS = 3_600_000;

/** The smallest a range is drawn, in px: one that falls on a day is still a
    capsule. */
export const CAPSULE_MIN_PX = 14;

type Likely = NonNullable<AmbitionProgressNow['likely']>;

/** The reader's two days a range runs between. */
interface Days {
  from: string;
  to: string;
}

const daysOf = (range: Likely, offsetMinutes: number): Days => ({
  from: dayOf(Date.parse(range.from), offsetMinutes),
  to: dayOf(Date.parse(range.to), offsetMinutes),
});

const todayOf = (now: Date, offsetMinutes: number): string => dayOf(now.getTime(), offsetMinutes);

/** A range of days as written, saying once what both ends share: "30 Jan",
    "25 – 30 Jan", "9 Apr – 5 May", "28 Dec – 4 Jan 2027". `word` writes one day
    and `between` stands between two. */
function rangeWords(
  { from, to }: Days,
  today: string,
  word: (date: Date, now: Date) => string,
  between: string,
): string {
  const [start, end, now] = [localDay(from), localDay(to), localDay(today)];
  if (from === to) return word(end, now);

  const sameMonth = from.slice(0, 7) === to.slice(0, 7);

  return `${sameMonth ? start.getDate() : word(start, now)}${between}${word(end, now)}`;
}

/** A range as the lanes write it: "25 – 30 Jan". */
export const shortRange = (range: Likely, now: Date, offsetMinutes: number): string =>
  rangeWords(daysOf(range, offsetMinutes), todayOf(now, offsetMinutes), shortDay, ' – ');

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

const completeWords = (reader: Reader): string =>
  reader === 'client' ? 'Every capability delivered' : 'Every capability holds';

export const isComplete = (row: AmbitionReportRow): boolean => row.progress.now.reason === 'complete';

/** The capability bar's four colours, one of which a chip takes. */
export type ChipTone = 'holds' | 'in-flight' | 'waiting' | 'not-started';

export interface ForecastChip {
  words: string;
  tone: ChipTone;
}

/** A lane's chip: how the likely finish moved over the period, or why there is
    none. Null for an ambition that has finished. */
export function forecastChip(row: AmbitionReportRow): ForecastChip | null {
  if (row.finishedOn !== null) return null;

  return progressChip(row.progress);
}

/** The chip for one ambition's progress, whether or not it has finished: how
    the likely finish moved, or why there is none. "Complete" where every
    capability is delivered. */
export function progressChip(progress: AmbitionProgress): ForecastChip {
  if (progress.now.reason === 'complete') return { words: 'Complete', tone: 'holds' };

  const { now, moved } = progress;
  /* No pace says the same as too early; the dotted line's tooltip says which. */
  if (now.likely === null) return { words: 'Too early to say', tone: 'not-started' };

  const days = plural(Math.abs(moved?.days ?? 0), 'day', 'days');

  switch (moved?.kind) {
    case 'sooner':
      return { words: `${days} sooner`, tone: 'holds' };
    case 'later':
      return { words: `${days} later`, tone: 'waiting' };
    case 'steady':
      return { words: 'Steady', tone: 'in-flight' };
    default:
      return { words: 'First forecast', tone: 'in-flight' };
  }
}

/** The line under the chip: "Likely 25 – 30 Jan", or that every capability is
    in. Null where there is nothing to say. */
export function forecastLine(row: AmbitionReportRow, reader: Reader, now: Date, offsetMinutes: number): string | null {
  if (row.finishedOn !== null) return null;
  if (isComplete(row)) return completeWords(reader);

  const { likely } = row.progress.now;

  return likely === null ? null : `Likely ${shortRange(likely, now, offsetMinutes)}`;
}

/** The one line under a phone's small lane. */
export function phoneLine(row: AmbitionReportRow, reader: Reader, now: Date, offsetMinutes: number): string {
  const count = countWords(row, reader);

  const ended = finishedWords(row, now, offsetMinutes);
  if (ended !== null) return `${count} · ${ended}`;
  if (isComplete(row)) return completeWords(reader);

  const { likely } = row.progress.now;

  return likely === null ? count : `${count} · likely ${shortRange(likely, now, offsetMinutes)}`;
}

/** Why there is no range yet, as the dotted line's tooltip says it. */
function noRangeTip({ progress }: AmbitionReportRow, reader: Reader): string {
  const { reason, needs } = progress.now;

  if (reason === 'no-pace') {
    const happened = reader === 'client' ? 'was delivered' : 'came to hold';

    return `Nothing ${happened} in the last three weeks`;
  }

  const more = needs ?? 0;
  const noun = more === 1 ? 'capability' : 'capabilities';
  const verb = reader === 'client' ? 'be delivered' : 'hold';

  return `${more} more ${noun} must ${verb} before there is a forecast`;
}

const PACE: Record<Likely['basis'], string> = {
  both: 'at the pace so far',
  'since-start': 'at the pace since it started',
  recent: 'at the pace of the last three weeks',
};

/** "Likely to finish between 25 and 30 January, at the pace so far". */
export function rangeTip(range: Likely, now: Date, offsetMinutes: number): string {
  const days = daysOf(range, offsetMinutes);
  const when = rangeWords(days, todayOf(now, offsetMinutes), longDay, ' and ');

  return `Likely to finish ${days.from === days.to ? 'on' : 'between'} ${when}, ${PACE[range.basis]}`;
}

/** "On 16 November the likely finish was 6 – 11 February". */
function outlineTip(row: AmbitionReportRow, was: Likely, now: Date, offsetMinutes: number): string {
  const today = todayOf(now, offsetMinutes);
  /* The period begins at a midnight cut at that day's offset, and the page sends
     today's: across a clock change `from` can fall an hour short of the day it
     names. Two hours on is inside it either way. */
  const start = dayOf(Date.parse(row.progress.from) + 2 * HOUR_MS, offsetMinutes);
  const when = longDay(localDay(start), localDay(today));

  return `On ${when} the likely finish was ${rangeWords(daysOf(was, offsetMinutes), today, longDay, ' – ')}`;
}

/** Whether a range runs past the end of the axis, and is cut flat there. */
export const isCut = (range: Likely, scale: Scale): boolean => Date.parse(range.to) >= scale.to;

/** Where a range is drawn on a lane. */
export interface Shape {
  x: number;
  width: number;
  /** It runs past the axis, and ends flat at its edge. */
  cut: boolean;
}

/** From the middle of its first day to the middle of its last, never left of
    today's line. One narrower than `minUnits` is widened about its middle, and
    held between today and the right edge. */
export function shapeOf(range: Likely, scale: Scale, now: Date, offsetMinutes: number, minUnits: number): Shape {
  const today = nowX(scale, now);
  const middle = (day: string) => Math.max(today, xOf(scale, dayStart(day, offsetMinutes) + 12 * HOUR_MS));
  const days = daysOf(range, offsetMinutes);
  const cut = isCut(range, scale);

  let x = middle(days.from);
  let end = cut ? 100 : middle(days.to);

  if (end - x < minUnits) {
    const width = Math.min(minUnits, 100 - today);
    x = Math.min(Math.max((x + end - width) / 2, today), 100 - width);
    end = x + width;
  }

  return { x, width: end - x, cut };
}

/** The marks one lane draws past today, each null where it draws none. */
export interface LaneForecast {
  /** The dotted line from today: to the range, or faded out to the edge where
      there is none, with the words over it and its tooltip. */
  ahead: { x: number; width: number; faded: boolean; words: string | null; tip: string | null } | null;
  /** The likely finish: the dates over it, its end date where it is cut, and its
      tooltip. */
  range: (Shape & { dates: string; end: string | null; tip: string }) | null;
  /** Where it stood at the start of the period. */
  outline: (Shape & { tip: string }) | null;
  /** The line from the outline's middle to the range's, and what it says. */
  move: { x1: number; x2: number; label: string } | null;
}

const middleOf = ({ x, width }: Shape): number => x + width / 2;

/** "← 12 days sooner · why" or "10 days later → why". */
function moveLabel(kind: 'sooner' | 'later', days: number, reason: string | null): string {
  const moved = `${plural(Math.abs(days), 'day', 'days')} ${kind}`;

  if (kind === 'sooner') return reason ? `← ${moved} · ${reason}` : `← ${moved}`;

  return reason ? `${moved} → ${reason}` : `${moved} →`;
}

/** Everything a lane draws past today. `minUnits` is the smallest width of a
    range, in the lane's own units. */
export function laneForecast(
  row: AmbitionReportRow,
  reader: Reader,
  scale: Scale,
  now: Date,
  offsetMinutes: number,
  minUnits: number,
): LaneForecast {
  if (row.finishedOn !== null || isComplete(row)) return { ahead: null, range: null, outline: null, move: null };

  const { likely, was } = drawnRanges(row);
  const today = nowX(scale, now);
  const shape = (of: Likely) => shapeOf(of, scale, now, offsetMinutes, minUnits);
  const endWords = (of: Likely) =>
    `to ${shortDay(localDay(daysOf(of, offsetMinutes).to), localDay(todayOf(now, offsetMinutes)))}`;

  const range: LaneForecast['range'] =
    likely === null
      ? null
      : {
          ...shape(likely),
          dates: shortRange(likely, now, offsetMinutes),
          end: isCut(likely, scale) ? endWords(likely) : null,
          tip: rangeTip(likely, now, offsetMinutes),
        };
  const outline: LaneForecast['outline'] =
    was === null ? null : { ...shape(was), tip: outlineTip(row, was, now, offsetMinutes) };

  const ahead: LaneForecast['ahead'] = range
    ? { x: today, width: Math.max(0, range.x - today), faded: false, words: null, tip: null }
    : { x: today, width: 100 - today, faded: true, words: 'Too early to say', tip: noRangeTip(row, reader) };

  const { moved } = row.progress;
  const move: LaneForecast['move'] =
    range && outline && (moved?.kind === 'sooner' || moved?.kind === 'later')
      ? { x1: middleOf(outline), x2: middleOf(range), label: moveLabel(moved.kind, moved.days, row.reason) }
      : null;

  return { ahead, range, outline, move };
}

/** What a lane's sentence adds for a screen reader: the likely finish and how
    far it moved. Empty for an ambition that has finished. */
export function forecastSentence(row: AmbitionReportRow, reader: Reader, now: Date, offsetMinutes: number): string {
  if (row.finishedOn !== null) return '';
  if (isComplete(row)) return `${completeWords(reader)}.`;

  const { now: figures, moved } = row.progress;
  if (figures.likely === null) return `Too early to say when it will finish. ${noRangeTip(row, reader)}.`;

  let since = 'This is the first forecast';
  if (moved?.kind === 'sooner' || moved?.kind === 'later') {
    const days = plural(Math.abs(moved.days), 'day', 'days');
    const why = row.reason ? `: ${row.reason}` : '';
    since = `That is ${days} ${moved.kind} than at the start of the period${why}`;
  } else if (moved?.kind === 'steady') {
    since = 'That is steady since the start of the period';
  }

  return `${rangeTip(figures.likely, now, offsetMinutes)}. ${since}.`;
}

/** What an ambition's own page says about when it is likely done. */
export interface ProgressHeader {
  chip: ForecastChip;
  /** One line beside the chip: the likely range and its basis, or why there is none. */
  line: string;
  /** The chip's tooltip heading: the period it compares with. */
  period: string;
  /** The chip's tooltip body: one line for each day's capabilities added or removed. */
  changes: string[];
}

/** The reason there is no range, in a sentence. */
function noRangeLine({ reason, needs }: AmbitionProgressNow, reader: Reader): string {
  if (reason === 'complete') return reader === 'client' ? 'Every capability is delivered' : completeWords(reader);
  if (reason === 'no-pace') {
    return reader === 'client'
      ? 'Nothing was delivered lately, so there is no forecast'
      : 'Nothing came to hold lately, so there is no forecast';
  }

  const more = needs ?? 0;
  const noun = more === 1 ? 'capability' : 'capabilities';
  const verb = reader === 'client' ? 'be delivered' : 'hold';

  return `Too early to say: ${more} more ${noun} must ${verb} before there is a forecast`;
}

/** "16 – 30 November": the period the chip compares with, from the read's own
    two instants, in the reader's days. */
function periodWords({ from, to }: AmbitionProgress, offsetMinutes: number): string {
  const today = dayOf(Date.parse(to), offsetMinutes);
  /* The period begins at a midnight cut at that day's offset, and the page sends
     today's: across a clock change `from` can fall an hour short of the day it
     names. Two hours on is inside it either way. */
  const start = dayOf(Date.parse(from) + 2 * HOUR_MS, offsetMinutes);

  return `Compared over ${rangeWords({ from: start, to: today }, today, longDay, ' – ')}`;
}

/** What `because` says, one line for each day and kind, oldest first, the
    capabilities added before those removed within a day. Nothing is summed. */
function changeLines(progress: AmbitionProgress, offsetMinutes: number): string[] {
  const today = localDay(dayOf(Date.parse(progress.to), offsetMinutes));
  const lines: string[] = [];

  for (const { day, added, removed } of [...progress.because].sort((a, b) => a.day.localeCompare(b.day))) {
    const when = longDay(localDay(day), today);

    if (added > 0) lines.push(`${plural(added, 'capability was', 'capabilities were')} added on ${when}`);
    if (removed > 0) lines.push(`${plural(removed, 'capability was', 'capabilities were')} removed on ${when}`);
  }

  return lines;
}

/** Everything the Progress section on an ambition's page says: its chip, its
    line, and the chip's tooltip. Every date and figure is the read's; "today"
    is the read's own `to`, not the browser's clock. */
export function progressHeader(
  progress: AmbitionProgress,
  offsetMinutes: number,
  reader: Reader = 'client',
): ProgressHeader {
  const { likely } = progress.now;
  const now = new Date(progress.to);

  return {
    chip: progressChip(progress),
    line: likely
      ? `Likely done ${shortRange(likely, now, offsetMinutes)}, ${PACE[likely.basis]}`
      : noRangeLine(progress.now, reader),
    period: periodWords(progress, offsetMinutes),
    changes: changeLines(progress, offsetMinutes),
  };
}
