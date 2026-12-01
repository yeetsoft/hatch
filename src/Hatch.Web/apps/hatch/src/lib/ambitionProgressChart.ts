/* The chart on an ambition's page: capabilities delivered against the
   capabilities the ambition holds, apart from the component that draws it.
   Nothing here touches React or the DOM.

   Every figure is the progress read's. This cuts them into the reader's days and
   places them: `x` and `top` are percents of the plot, from its left and from its
   top, so an svg with a 100 by 100 view box and an element placed in percent
   agree. "Today" is the read's own `to`, as in `progressHeader`. */

import { CAPSULE_MIN_PX, isCut, progressHeader, rangeTip, shapeOf } from './ambitionForecast';
import {
  CAP_DAYS,
  dayOf,
  dayStart,
  dayWords,
  dayX,
  holdsVerb,
  inUnits,
  laneMonths,
  localDay,
  MARGIN_DAYS,
  MONTH_ROOM_PX,
  nowX,
  type MonthMark,
} from './ambitionLanes';
import { shortDay } from './ambitionReport';
import type { Reader } from './reportSettings';
import type { Scale } from './timeline';
import type { AmbitionProgress } from '../types';

const DAY_MS = 86_400_000;

/** How far the axis runs past today where there is no range. */
const NO_RANGE_DAYS = 28;

/** How far the axis runs before today where nothing says when the ambition began. */
const NO_START_DAYS = 14;

/** The most steps up the side, nought not counted. */
const SIDE_STEPS = 5;

/** A character of a change's label in px, at the label size, rounded up. */
export const LABEL_CHAR_PX = 7;

/** The room left between two labels, in px. */
export const LABEL_GAP_PX = 8;

/** What the legend can name, in the order it names them. */
export const CHART_LEGEND = [
  { mark: 'delivered', words: 'Delivered' },
  { mark: 'scope', words: 'Capabilities in the ambition' },
  { mark: 'in-progress', words: 'In progress' },
  { mark: 'today', words: 'Today' },
  { mark: 'finish', words: 'Likely finish' },
  { mark: 'range', words: 'Likely range' },
] as const;

type LegendEntry = { mark: (typeof CHART_LEGEND)[number]['mark']; words: string };

/** The legend in the board's words: the delivered mark reads "Hold" and the
    in-progress mark "In flight". Every other entry is the client's. */
const TEAM_LEGEND_WORDS: Partial<Record<LegendEntry['mark'], string>> = {
  delivered: 'Hold',
  'in-progress': 'In flight',
};

/** The legend entries, in the reader's words. */
export function legendWords(reader: Reader): LegendEntry[] {
  return CHART_LEGEND.map(({ mark, words }) => ({
    mark,
    words: (reader === 'team' && TEAM_LEGEND_WORDS[mark]) || words,
  }));
}

/** One step of either line: where it rises or falls, and its tooltip. */
export interface ChartStep {
  line: 'delivered' | 'scope';
  day: string;
  x: number;
  /** The higher end of the step, and how far down it reaches. */
  top: number;
  height: number;
  tip: string;
}

/** The words beside a change of scope. `at` is the label's left edge where
    `anchor` is `start`, and its right edge where it is `end`. */
export interface ChartLabel {
  day: string;
  anchor: 'start' | 'end';
  at: number;
  top: number;
  words: string;
}

export interface ProgressChart {
  /** What a screen reader hears for the whole chart. */
  sentence: string;
  /** The whole numbers up the side. */
  ticks: { count: number; top: number }[];
  /** The months along the bottom. */
  months: MonthMark[];
  /** The delivered step line, and the tint beneath it, as svg paths. */
  delivered: { line: string; area: string };
  /** The line of capabilities held: to today, and dashed past it. */
  scope: { line: string; ahead: string };
  today: number;
  /** Both lines' steps, left to right. */
  steps: ChartStep[];
  /** The labels there is room for. A step with none still has its tooltip. */
  labels: ChartLabel[];
  /** The capabilities in progress, above the delivered count at today. */
  bar: { x: number; top: number; height: number; tip: string } | null;
  /** From the delivered count at today to the scope line at each end of the
      likely range: its triangle as svg points, and the box around it. */
  fan: { points: string; x: number; width: number; top: number; height: number; tip: string } | null;
  /** The likely range, lying on the scope line at `top`. */
  band: { x: number; width: number; top: number; tip: string; cut: boolean } | null;
  /** The end date of a range cut at the right edge. */
  end: { words: string; top: number } | null;
  /** The marks this chart draws, in words. */
  legend: LegendEntry[];
}

const capabilities = (n: number) => `${n} ${n === 1 ? 'capability' : 'capabilities'}`;

/** A number as a path writes it: no more than four places. */
const num = (n: number): number => Math.round(n * 10_000) / 10_000;

/**
 * The axis: from the reader's midnight of the day the ambition started - or of
 * its first capability, or two weeks back where it has neither - to the end of
 * the seventh day after the likely range, or of the twenty-eighth after today
 * where there is none. Never further than 26 weeks past today.
 */
export function chartAxis(progress: AmbitionProgress, offsetMinutes: number): Scale {
  const midnight = (instant: string) => dayStart(dayOf(Date.parse(instant), offsetMinutes), offsetMinutes);
  const today = midnight(progress.to);

  const firsts = [
    ...progress.scopeSteps.map((step) => midnight(step.at)),
    ...progress.deliveries.map((delivery) => dayStart(delivery.day, offsetMinutes)),
  ];
  let from = today - NO_START_DAYS * DAY_MS;
  if (progress.startedAt !== null) from = midnight(progress.startedAt);
  else if (firsts.length > 0) from = Math.min(...firsts);

  const { likely } = progress.now;
  const end = likely ? midnight(likely.to) + (MARGIN_DAYS + 1) * DAY_MS : today + (NO_RANGE_DAYS + 1) * DAY_MS;

  return { from, to: Math.min(end, today + (CAP_DAYS + 1) * DAY_MS) };
}

/** The smallest of 1, 2, 5, 10, 20, 50 and so on that reaches `largest` in no
    more than five steps. */
function sideStep(largest: number): number {
  for (let power = 1; ; power *= 10) {
    const step = [power, 2 * power, 5 * power].find((s) => s * SIDE_STEPS >= largest);
    if (step !== undefined) return step;
  }
}

/** The numbers up the side of a scale that tops out at `largest`: nought, each
    step above it, and the largest itself, which takes the place of a number half
    a step or less below it. */
export function sideTicks(largest: number): number[] {
  const step = sideStep(largest);
  const ticks: number[] = [];
  for (let count = 0; largest - count > step / 2; count += step) ticks.push(count);

  return [...ticks, largest];
}

interface Change {
  day: string;
  before: number;
  count: number;
}

/** The count the ambition started with, and each later day that left it holding a
    different number. Several changes on a day are one, which ends on the last
    count. With no start day, the first day of any is the opening. */
export function scopeChanges(
  { startedAt, scopeSteps }: AmbitionProgress,
  offsetMinutes: number,
): { opening: number; changes: Change[] } {
  const days = new Map<string, number>();
  for (const step of [...scopeSteps].sort((a, b) => Date.parse(a.at) - Date.parse(b.at))) {
    days.set(dayOf(Date.parse(step.at), offsetMinutes), step.scope);
  }

  const [first = ''] = days.keys();
  const openingDay = startedAt === null ? first : dayOf(Date.parse(startedAt), offsetMinutes);

  let opening = 0;
  let before = 0;
  const changes: Change[] = [];

  for (const [day, count] of days) {
    if (day <= openingDay) opening = count;
    else if (count !== before) changes.push({ day, before, count });
    before = count;
  }

  return { opening, changes };
}

/** The labels that fit, left to right: each starts at its change, or ends there
    where it would pass the right edge, and one that would run into the last one
    kept is left out. */
function fitLabels(labels: { day: string; x: number; top: number; words: string }[], width: number): ChartLabel[] {
  const gap = inUnits(LABEL_GAP_PX, width);
  const kept: ChartLabel[] = [];
  let taken = -Infinity;

  for (const { day, x, top, words } of labels) {
    const room = inUnits(words.length * LABEL_CHAR_PX, width);
    const anchor = x + room > 100 ? 'end' : 'start';
    /* One that ends at its change is never pushed off the left edge. */
    const at = anchor === 'end' ? Math.max(x, Math.min(room, 100)) : x;
    const left = anchor === 'end' ? at - room : at;
    if (left < taken + gap) continue;

    kept.push({ day, anchor, at: num(at), top, words });
    taken = left + room;
  }

  return kept;
}

/** Everything the chart draws. `width` is the plot's width in px, which says
    which labels and months there is room for. */
export function progressChart(
  progress: AmbitionProgress,
  offsetMinutes: number,
  width: number,
  reader: Reader = 'client',
): ProgressChart {
  const now = new Date(progress.to);
  const todayDay = dayOf(now.getTime(), offsetMinutes);
  const scale = chartAxis(progress, offsetMinutes);
  const today = num(nowX(scale, now));
  const xOfDay = (day: string) => num(dayX(scale, day, now, offsetMinutes));
  const when = (day: string) => dayWords(day, todayDay);

  const { scope, delivered, likely } = progress.now;
  const inProgress = progress.capabilities.filter((c) => c.state === 'in-progress').length;
  const { opening, changes } = scopeChanges(progress, offsetMinutes);

  /* A chart of no capabilities still has a scale: one. */
  const largest = Math.max(1, scope, opening, ...changes.map((c) => c.count), delivered + inProgress);
  const topOf = (count: number) => num(100 - (count / largest) * 100);

  let sum = 0;
  const rises = [...progress.deliveries]
    .sort((a, b) => a.day.localeCompare(b.day))
    .map(({ day, count }) => {
      const before = sum;
      sum += count;

      return { day, count, before, after: sum };
    });

  const path = (from: number, corners: { day: string; after: number }[]) =>
    [`M 0 ${topOf(from)}`, ...corners.map((c) => `H ${xOfDay(c.day)} V ${topOf(c.after)}`), `H ${today}`].join(' ');
  const line = path(0, rises);

  const step = (kind: ChartStep['line'], day: string, from: number, to: number, tip: string): ChartStep => ({
    line: kind,
    day,
    x: xOfDay(day),
    top: topOf(Math.max(from, to)),
    height: num(Math.abs(topOf(from) - topOf(to))),
    tip,
  });

  const steps = [
    ...rises.map((r) =>
      step(
        'delivered',
        r.day,
        r.before,
        r.after,
        reader === 'client'
          ? `${when(r.day)}: ${capabilities(r.count)} delivered, ${r.after} Delivered in all`
          : `${when(r.day)}: ${capabilities(r.count)} came to hold, ${r.after} ${holdsVerb(r.after, reader)} in all`,
      ),
    ),
    ...changes.map((c) => {
      const verb = c.count > c.before ? 'added' : 'removed';
      const much = capabilities(Math.abs(c.count - c.before));

      return step('scope', c.day, c.before, c.count, `${when(c.day)}: ${much} ${verb}, ${c.count} in scope`);
    }),
  ].sort((a, b) => a.day.localeCompare(b.day));

  const labels = fitLabels(
    changes.map((c) => {
      const sign = c.count > c.before ? '+' : '−';

      return {
        day: c.day,
        x: xOfDay(c.day),
        top: topOf(Math.max(c.before, c.count)),
        words: `${sign}${capabilities(Math.abs(c.count - c.before))}, ${when(c.day)}`,
      };
    }),
    width,
  );

  const bar: ProgressChart['bar'] =
    inProgress > 0
      ? {
          x: today,
          top: topOf(delivered + inProgress),
          height: num(topOf(delivered) - topOf(delivered + inProgress)),
          tip:
            reader === 'client'
              ? `Today: ${delivered} Delivered, ${inProgress} In progress, of ${scope}`
              : `Today: ${delivered} ${holdsVerb(delivered, reader)}, ${inProgress} in flight, of ${scope}`,
        }
      : null;

  let fan: ProgressChart['fan'] = null;
  let band: ProgressChart['band'] = null;
  let end: ProgressChart['end'] = null;
  if (likely) {
    const shape = shapeOf(likely, scale, now, offsetMinutes, inUnits(CAPSULE_MIN_PX, width));
    const x = num(shape.x);
    const right = num(shape.x + shape.width);
    const top = topOf(scope);
    const tip = rangeTip(likely, now, offsetMinutes);

    fan = {
      points: `${today},${topOf(delivered)} ${x},${top} ${right},${top}`,
      x: today,
      width: num(right - today),
      top,
      height: num(topOf(delivered) - top),
      tip,
    };
    band = { x, width: num(right - x), top, tip, cut: shape.cut };

    if (isCut(likely, scale)) {
      const last = dayOf(Date.parse(likely.to), offsetMinutes);
      end = { words: `to ${shortDay(localDay(last), localDay(todayDay))}`, top };
    }
  }

  const drawn: Partial<Record<LegendEntry['mark'], boolean>> = {
    'in-progress': bar !== null,
    finish: band !== null,
    range: fan !== null,
  };

  return {
    sentence:
      reader === 'client'
        ? `${delivered} of ${scope} ${scope === 1 ? 'capability is' : 'capabilities are'} delivered. ${progressHeader(progress, offsetMinutes).line}.`
        : `${delivered} of ${scope} ${scope === 1 ? 'capability' : 'capabilities'} ${holdsVerb(delivered, reader)}. ${progressHeader(progress, offsetMinutes, reader).line}.`,
    ticks: sideTicks(largest).map((count) => ({ count, top: topOf(count) })),
    months: laneMonths(scale, offsetMinutes, inUnits(MONTH_ROOM_PX, width)),
    delivered: { line, area: `${line} V ${topOf(0)} H 0 Z` },
    scope: { line: path(opening, changes.map((c) => ({ day: c.day, after: c.count }))), ahead: `M ${today} ${topOf(scope)} H 100` },
    today,
    steps,
    labels,
    bar,
    fan,
    band,
    end,
    legend: legendWords(reader).filter(({ mark }) => drawn[mark] !== false),
  };
}
