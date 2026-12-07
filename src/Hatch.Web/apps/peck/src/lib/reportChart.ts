/**
 * Every place and figure of the "In and out" chart, worked out in one place so
 * the component only puts them down. Pure: no React, no DOM. A day is a string,
 * `2026-11-30`; see reportPeriod.ts.
 */
import type { ListReport } from '../keep/report';
import { addDays, dateWords, dayWords, daysOf, mondayOf, shortDayWords, weekWords, type Period } from './reportPeriod';

/** The most days drawn one pair each; a longer period is drawn by week. */
export const MOST_DAYS_BY_DAY = 31;

/** The px the chart is drawn in. */
export const PLOT_HEIGHT = 160;
/** Room above the tallest bar for its number. */
export const TOP = 20;
/** Room under the baseline for the name of a day. */
export const FOOT = 26;
export const HEIGHT = TOP + PLOT_HEIGHT + FOOT;
/** The fixed axis's width, beside the part that scrolls. */
export const AXIS_WIDTH = 34;
/** The least px a day gets: the width of its name. Past it the plot scrolls instead of the bars narrowing. */
export const LEAST_PITCH = 40;
/** The widest a bar is drawn, however much room a day has. */
export const MOST_BAR = 32;
/** The px between the two bars of a pair. */
export const GAP = 3;
/** The px each side of a pair, in its day's room, at the least. */
const MARGIN = 4;
/** What a digit of a number above a bar is wide, in px. */
const DIGIT = 7.5;
/** A bar with something in it is never drawn thinner than this. */
const LEAST_HEIGHT = 2;

export type Unit = 'day' | 'week';

/** One day, or one week, with what came in and went out in it. The table is these rows. */
export interface Bucket {
  /** Its day, or its Monday. */
  first: string;
  /** Under its pair: `Mon 30`, or `30 Nov` for a week. */
  label: string;
  /** What names it in a sentence and in the table: `Mon 30 Nov`, `Week of 30 Nov`. */
  words: string;
  cameIn: number;
  done: number;
  dropped: number;
  /** Done and dropped. */
  wentOut: number;
}

export interface Bar {
  x: number;
  y: number;
  width: number;
  height: number;
  value: number;
}

export interface PlacedBucket extends Bucket {
  /** The room this day has, a hit area as tall as the plot. */
  slot: { x: number; width: number };
  /** The bar for came in, always the left; then went out. */
  inBar: Bar;
  outBar: Bar;
  /** What a screen reader says of the pair. */
  say: string;
}

export interface Tick {
  value: number;
  y: number;
}

export interface Chart {
  unit: Unit;
  /** The group's name, a screen reader says it. */
  name: string;
  /** One sentence that sums the chart up; the table is the full alternative. */
  sentence: string;
  /** Nothing came in or went out in any day: no axis, no bars. */
  empty: boolean;
  buckets: PlacedBucket[];
  ticks: Tick[];
  /** The y of the baseline. */
  baseline: number;
  /** The px width of the plot, wider than the room it was given only past the least pitch. */
  plotWidth: number;
  pitch: number;
  barWidth: number;
  /** Whether each bar's number is drawn, or only the number of the pair pointed at. */
  showNumbers: boolean;
  legend: { label: string; side: 'came-in' | 'went-out' }[];
}

const LEGEND: Chart['legend'] = [
  { label: 'Came in', side: 'came-in' },
  { label: 'Went out', side: 'went-out' },
];

/** The number of days a period covers. */
function daysIn(period: Period): string[] {
  const { first, last } = daysOf(period);
  const days: string[] = [];
  for (let day = first; day <= last; day = addDays(day, 1)) days.push(day);
  return days;
}

/** The rows the chart draws and the table lists: a row a day for up to 31 days, else a row a week named by its Monday. */
export function inAndOutRows(days: ListReport['days'], period: Period, now: Date): { unit: Unit; rows: Bucket[] } {
  const every = daysIn(period);
  const byDay = new Map(days.map((row) => [row.day, row]));
  const unit: Unit = every.length <= MOST_DAYS_BY_DAY ? 'day' : 'week';
  const rows: Bucket[] = [];

  for (const day of every) {
    const row = byDay.get(day) ?? { day, cameIn: 0, done: 0, dropped: 0 };
    const first = unit === 'day' ? day : mondayOf(day);
    let bucket = rows[rows.length - 1];
    if (!bucket || bucket.first !== first) {
      bucket = {
        first,
        label: unit === 'day' ? shortDayWords(day) : dateWords(first, false),
        words: unit === 'day' ? dayWords(day, now) : weekWords(first, now),
        cameIn: 0,
        done: 0,
        dropped: 0,
        wentOut: 0,
      };
      rows.push(bucket);
    }
    bucket.cameIn += row.cameIn;
    bucket.done += row.done;
    bucket.dropped += row.dropped;
    bucket.wentOut += row.done + row.dropped;
  }
  return { unit, rows };
}

/** Whole-number ticks from nothing up to at or above `largest`: a step of 1 up to 5, else 2, 5, 10, 20, 50... with at most five steps. */
export function ticksFor(largest: number): number[] {
  let step = 1;
  for (let power = 1; Math.ceil(largest / step) > 5; power *= 10) {
    for (const mantissa of [2, 5, 10]) {
      step = mantissa * power;
      if (Math.ceil(largest / step) <= 5) break;
    }
  }
  const values: number[] = [];
  for (let value = 0; value < largest + step; value += step) {
    values.push(value);
    if (value >= largest) break;
  }
  return values;
}

const plural = (count: number, word: string) => `${count} ${word}${count === 1 ? '' : 's'}`;

/**
 * The chart for `days` over `period`, in `width` px of room for the plot (the
 * card less its axis). Bars narrow to fit, down to the width of a day's name;
 * past that the plot is wider than `width` and scrolls.
 */
export function inAndOutChart(days: ListReport['days'], period: Period, width: number, now: Date): Chart {
  const { unit, rows } = inAndOutRows(days, period, now);
  const largest = Math.max(0, ...rows.map((row) => Math.max(row.cameIn, row.wentOut)));
  const empty = largest === 0;
  const ticks = ticksFor(largest);
  const top = ticks[ticks.length - 1] || 1;

  const pitch = Math.max(LEAST_PITCH, width / rows.length);
  const pair = Math.min(pitch - 2 * MARGIN, 2 * MOST_BAR + GAP);
  const barWidth = (pair - GAP) / 2;
  const baseline = TOP + PLOT_HEIGHT;

  const bar = (x: number, value: number): Bar => {
    const height = value === 0 ? 0 : Math.max(LEAST_HEIGHT, (value / top) * PLOT_HEIGHT);
    return { x, y: baseline - height, width: barWidth, height, value };
  };

  const buckets = rows.map((row, index): PlacedBucket => {
    const left = index * pitch + (pitch - pair) / 2;
    return {
      ...row,
      slot: { x: index * pitch, width: pitch },
      inBar: bar(left, row.cameIn),
      outBar: bar(left + barWidth + GAP, row.wentOut),
      say: `${row.words}: ${row.cameIn} came in, ${row.wentOut} went out`,
    };
  });

  const total = (pick: (row: Bucket) => number) => rows.reduce((sum, row) => sum + pick(row), 0);
  // The busiest is the most in plus out, the earliest on a tie.
  const busiest = rows.reduce((best, row) => (row.cameIn + row.wentOut > best.cameIn + best.wentOut ? row : best), rows[0]);
  const sentence = empty
    ? `Nothing came in or went out in this period.`
    : `${total((row) => row.cameIn)} came in and ${total((row) => row.wentOut)} went out over ${plural(rows.length, unit)}. ` +
      `The busiest ${unit} was ${busiest.words}, with ${busiest.cameIn} in and ${busiest.wentOut} out.`;

  return {
    unit,
    name: `In and out, by ${unit}`,
    sentence,
    empty,
    buckets,
    ticks: ticks.map((value) => ({ value, y: baseline - (value / top) * PLOT_HEIGHT })),
    baseline,
    plotWidth: pitch * rows.length,
    pitch,
    barWidth,
    showNumbers: barWidth >= String(largest).length * DIGIT,
    legend: LEGEND,
  };
}
