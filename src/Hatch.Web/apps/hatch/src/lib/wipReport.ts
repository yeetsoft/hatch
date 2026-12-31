/* The WIP-over-time report's geometry and every sentence it says, apart from
   the component - the same split lib/decisionsOwed.ts and lib/cumulativeFlow.ts
   make from theirs: this app has no DOM test setup, so what can be wrong lives
   in a function with a test beside it.

   Stepped, not smoothed: a step is read at its `end` and holds for its own
   slot, so a value's run is flat from `xOf(start)` to `xOf(end)` and only
   changes at the boundary - never interpolated across it. A limit that steps
   the same way breaks wherever a step sets none. */

import type { IssueType, WipReport, WipReportSlice, WipReportSliceStep, WipReportStep } from '../types';
import { CHART_UNITS, xOf, type Scale } from './timeline';
import { multipleAside, sliceWords } from './wip';

/** One step's slot, in the pane's own units (`0..CHART_UNITS`): the flat run
    `xOf(start)` to `xOf(end)` the step's own value holds for. */
export interface StepSlot {
  x: number;
  width: number;
}

/** A slice's title in a sentence: `lib/wip.ts`'s `sliceWords`, first letter
    capitalised the way a heading reads - "Stories, bugs, and work tickets",
    "Epics and work tickets with children". */
export function sliceTitle(types: IssueType[]): string {
  const words = sliceWords(types);
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/** The top of a slice's own y-scale: the larger of the tallest `load +
    parked` and the limit across every step, at least 1, rounded up so the
    tallest step is never cut off mid-pixel. */
export function plotTop(slice: Pick<WipReportSlice, 'steps'>): number {
  const stacks = slice.steps.map((step) => step.load + step.parked);
  const limits = slice.steps.map((step) => step.limit ?? 0);

  return Math.max(1, Math.ceil(Math.max(0, ...stacks, ...limits)));
}

/** Every step's slot, `xOf(start)` to `xOf(end)`, in `CHART_UNITS`. `report`
    may be the whole answer or just its `steps` - every slice's own line up
    with these. */
export function stepSlots(report: Pick<WipReport, 'steps'>, scale: Scale): StepSlot[] {
  return report.steps.map((step) => {
    const x = xOf(scale, step.start);
    return { x, width: Math.max(0, xOf(scale, step.end) - x) };
  });
}

/** The index of the slot an `x` in pane units falls in, clamped to
    `[0, CHART_UNITS]` first - a fast pointer move can report a clientX just
    outside the measured rect. `null` with no steps. */
export function stepIndexAt(slots: StepSlot[], x: number): number | null {
  if (slots.length === 0) return null;

  const clamped = Math.min(CHART_UNITS, Math.max(0, x));
  const index = slots.findIndex((slot) => clamped < slot.x + slot.width);

  return index === -1 ? slots.length - 1 : index;
}

const round = (n: number): number => Math.round(n * 100) / 100;

/** `v` placed in actual pixels against `top`: `0` at `h`, `top` at `0`. */
function plotY(v: number, top: number, h: number): number {
  return top > 0 ? h - (v / top) * h : h;
}

/** `slot` placed in actual pixels, `[left, right]`. */
function plotX(slot: StepSlot, w: number): [number, number] {
  return [(slot.x * w) / CHART_UNITS, ((slot.x + slot.width) * w) / CHART_UNITS];
}

/** Every run of consecutive indices whose own value (read by `at`) is not
    null - the stretches a stepped line draws, broken wherever one sets
    none. */
function runsOf<T>(items: T[], at: (item: T) => number | null): number[][] {
  const runs: number[][] = [];
  let current: number[] = [];

  items.forEach((item, i) => {
    if (at(item) === null) {
      if (current.length > 0) runs.push(current);
      current = [];
    } else {
      current.push(i);
    }
  });
  if (current.length > 0) runs.push(current);

  return runs;
}

/** One run's own staircase, as an SVG path's `d`, open (no `Z`, no baseline):
    each index's flat run at its own value, with a vertical riser at the
    boundary to the next index's value, so the line never slopes across a
    step's edge. */
function staircase(indices: number[], slots: StepSlot[], valueOf: (i: number) => number, top: number, w: number, h: number): string {
  const points: [number, number][] = [];

  indices.forEach((index, k) => {
    const [left, right] = plotX(slots[index], w);
    const y = plotY(valueOf(index), top, h);
    points.push([left, y], [right, y]);
    if (k < indices.length - 1) points.push([right, plotY(valueOf(indices[k + 1]), top, h)]);
  });

  return points.map(([x, y], i) => `${i === 0 ? 'M' : 'L'}${round(x)},${round(y)}`).join(' ');
}

/** The filled area under `values`, stepped: one flat run per slot, closed
    along the baseline (`h`). `''` with no slots.

    Two of these, one painted over the other - parked's full stack
    (`load + parked`) beneath, load's own on top - are how the component
    draws parked stacked above load with no second fill rule: the top one
    simply covers the bottom part of the one underneath. */
export function areaPath(values: number[], slots: StepSlot[], top: number, w: number, h: number): string {
  if (slots.length === 0) return '';

  const indices = slots.map((_, i) => i);
  const line = staircase(indices, slots, (i) => values[i], top, w, h);
  const [firstLeft] = plotX(slots[0], w);
  const [, lastRight] = plotX(slots[slots.length - 1], w);

  return `${line} L${round(lastRight)},${round(h)} L${round(firstLeft)},${round(h)} Z`;
}

/** The limit's own line, stepped the same way `areaPath` steps its values: a
    run per stretch where a step sets a limit, broken wherever one does not -
    `limit: null` breaks the line rather than drawing through it. `''` where
    no step ever sets one. */
export function limitPath(slice: Pick<WipReportSlice, 'steps'>, slots: StepSlot[], top: number, w: number, h: number): string {
  const runs = runsOf(slice.steps, (step) => step.limit);

  return runs.map((run) => staircase(run, slots, (i) => slice.steps[i].limit!, top, w, h)).join(' ');
}

/** The idle strip's own top: the tallest idle count across the window, at
    least 1 - its own scale, shared across every slice's block since idle
    runners are one number a step and not a slice's own. */
export function idleTop(steps: WipReportStep[]): number {
  return Math.max(1, ...steps.map((step) => step.idleRunners));
}

/** One step's idle bar, in actual pixels. */
export interface IdleBar {
  x: number;
  width: number;
  height: number;
  value: number;
}

/** The idle strip's bars, each a step's own slot and a height against
    `idleTop`. */
export function idleBars(steps: WipReportStep[], slots: StepSlot[], w: number, h: number): IdleBar[] {
  const top = idleTop(steps);

  return steps.map((step, i) => {
    const [left, right] = plotX(slots[i], w);

    return {
      x: round(left),
      width: round(right - left),
      height: round(top > 0 ? (step.idleRunners / top) * h : 0),
      value: step.idleRunners,
    };
  });
}

/** The hover card's four lines: load, parked, the limit - with how a
    multiple was reached ("3 × 10 runners", `lib/wip.ts`'s own wording) and
    whether this step sat at it - and idle runners. */
export function hoverLines(step: WipReportSliceStep, idleRunners: number): string[] {
  const aside = multipleAside({ perRunner: step.perRunner, runners: step.runners });
  const limit =
    step.limit === null
      ? 'Limit: none'
      : `Limit: ${step.limit}${aside ? ` (${aside})` : ''}${step.atLimit ? ' - at the limit' : ''}`;

  return [`Load: ${step.load}`, `Exempt: ${step.parked}`, limit, `Idle runners: ${idleRunners}`];
}

/** Whether there is anything to draw: no slices, or no steps. */
export function isEmpty(report: Pick<WipReport, 'slices' | 'steps'>): boolean {
  return report.slices.length === 0 || report.steps.length === 0;
}

/** A block's own text alternative, read with no hover needed: the slice's
    title, its peak, the newest limit it was given - with how a multiple was
    reached - and whether any step sat at it. */
export function chartLabel(slice: WipReportSlice): string {
  const peak = Math.max(0, ...slice.steps.map((step) => step.load + step.parked));
  const newest = [...slice.steps].reverse().find((step) => step.limit !== null) ?? null;
  const aside = newest ? multipleAside({ perRunner: newest.perRunner, runners: newest.runners }) : null;
  const atLimit = slice.steps.some((step) => step.atLimit);

  return (
    `${sliceTitle(slice.types)}, peaking at ${peak}` +
    (newest !== null ? `, limit ${newest.limit}${aside ? ` (${aside})` : ''}` : '') +
    (atLimit ? ', at the limit' : '')
  );
}
