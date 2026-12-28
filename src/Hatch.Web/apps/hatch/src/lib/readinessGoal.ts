/* An area's goal on the Readiness page: the words it is drawn in and the writes that set, change and clear it, apart
   from the components that draw it - the same split readinessShaping.ts makes, and for the same reason: what can be
   wrong lives in a function with a test beside it.

   Every write answers null on success or the server's own refusal sentence, never throwing. */

import { clearAreaGoal, setAreaGoal, slotAreaGoal } from '../api/client';
import type { ReadinessArea, ReadinessGap, ReadinessGoal } from '../types';
import { message } from './errors';
import { goalDay } from './readiness';
import type { LevelLabel, ScaleLevel } from './readinessLadder';
import { ordinal } from './trains';
import { TOP_LEVEL } from './trl';

export { goalCounts, goalDay } from './readiness';

/** Where a goal stands: reached, its day gone by with it unreached, or still to reach. */
export type GoalState = 'met' | 'past' | 'unmet';

export function goalState(goal: Pick<ReadinessGoal, 'met' | 'pastDate'>): GoalState {
  if (goal.met) return 'met';
  return goal.pastDate ? 'past' : 'unmet';
}

/** What the row writes in the goal's column: `Goal · 31 Mar`, or `Goal` where no day is set. */
export function goalCaption(goal: Pick<ReadinessGoal, 'by'>): string {
  return goal.by === null ? 'Goal' : `Goal · ${goalDay(goal.by)}`;
}

/** The levels a goal may be set at: every one above the area's own, up to 9. */
export function goalLevels(levels: readonly ScaleLevel[], area: Pick<ReadinessArea, 'level'>): ScaleLevel[] {
  return levels.filter((level) => level.level > (area.level ?? 0) && level.level <= TOP_LEVEL);
}

/** The level a new goal starts on: the one above the area's own, or null at 9, where nothing is left to aim at. */
export function nextGoalLevel(area: Pick<ReadinessArea, 'level'>): number | null {
  const next = (area.level ?? 0) + 1;
  return next > TOP_LEVEL ? null : next;
}

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** The line over the gap: "The gap: 3 capabilities between TRL 5 and 7 that do not hold yet." */
export function gapSentence(level: number, goal: Pick<ReadinessGoal, 'level' | 'gap'>, label: LevelLabel = 'TRL'): string {
  if (goal.gap.length === 0) return `No capability between ${label} ${level} and ${goal.level} is waiting to hold.`;

  return `The gap: ${plural(goal.gap.length, 'capability', 'capabilities')} between ${label} ${level} and ${goal.level} that ${
    goal.gap.length === 1 ? 'does' : 'do'
  } not hold yet.`;
}

/** The line under an unmet goal where nothing is written at its level: it could never be met as things stand. */
export function nothingWrittenSentence(goal: Pick<ReadinessGoal, 'level'>, label: LevelLabel = 'TRL'): string {
  const above = goal.level >= TOP_LEVEL ? '' : ' or above';

  return `Nothing is written at ${label} ${goal.level}${above}. A goal cannot be met until something is.`;
}

/** The line where an area has no goal: "No goal is set. Billing stands at TRL 4." */
export function noGoalSentence(area: Pick<ReadinessArea, 'name' | 'level'>, label: LevelLabel = 'TRL'): string {
  return `No goal is set. ${area.name} stands at ${label} ${area.level}.`;
}

/** Sets or changes an area's goal. A blank day is no day. Answers null on success or the refusal. */
export async function writeSetGoal(id: number, level: number, by: string): Promise<string | null> {
  try {
    await setAreaGoal(id, { level, by: by.trim() === '' ? null : by.trim() });
    return null;
  } catch (err) {
    return message(err);
  }
}

/** Clears an area's goal. Answers null on success or the refusal. */
export async function writeClearGoal(id: number): Promise<string | null> {
  try {
    await clearAreaGoal(id);
    return null;
  } catch (err) {
    return message(err);
  }
}

/** What putting an area's gap on the board takes on and leaves. `carries` are the gap rows with nothing behind them
    (`covered === false`, so a read without the field offers none); `staying` is the rest. Both keep the gap's order. */
export interface SlotPlan {
  title: string;
  dueText: string | null;
  carries: ReadinessGap[];
  staying: ReadinessGap[];
}

export function slotPlan(area: Pick<ReadinessArea, 'name' | 'goal'>): SlotPlan {
  const goal = area.goal ?? null;
  if (goal === null) return { title: area.name, dueText: null, carries: [], staying: [] };

  return {
    title: `${area.name} to TRL ${goal.level}`,
    dueText: goal.by === null ? null : goalDay(goal.by, true),
    carries: goal.gap.filter((gap) => gap.covered === false),
    staying: goal.gap.filter((gap) => gap.covered !== false),
  };
}

/** The line that opens the dialog: "One ambition, Billing to TRL 6, in the AER board's first column, due 30 Jun 2027." */
export function slotFilesSentence(plan: Pick<SlotPlan, 'title' | 'dueText'>, projectKey?: string): string {
  const column = projectKey ? `the ${projectKey} board's first column` : "the project's first column";

  return `One ambition, ${plan.title}, in ${column}${plan.dueText === null ? '' : `, due ${plan.dueText}`}.`;
}

/** The line under a gap where every capability has work behind it. */
export const NOTHING_TO_SLOT = 'Everything in the gap has work behind it, so there is nothing more to put on the board.';

/** The line that closes the dialog: what the filed ambition does next. */
export const SLOT_WAITS = 'The ambition waits for you to start it. Its passes carve the epics and judge each capability until it holds.';

/** What leads the line where a goal is on the board, before the key's link. */
export const BOARD_AS = 'On the board as';

/** Where a goal is on the board: "On the board as AER-160". */
export const boardSentence = (board: { key: string }): string => `${BOARD_AS} ${board.key}`;

/** The one line saying what an area's climb is doing: the words, and the ticket keys that follow them. */
export interface ClimbLine {
  lead: string;
  keys: string[];
}

/** What the line says, or null where there is nothing to: no climb to read, or at rest with nothing left open. With keys,
    the lead ends where the first of them goes and a full stop follows the last. */
export function climbLine(area: Pick<ReadinessArea, 'climb'>, label: LevelLabel = 'TRL'): ClimbLine | null {
  const climb = area.climb ?? null;
  if (climb === null) return null;

  if (climb.state === 'climbing') {
    if (climb.level == null) return null;
    const to = `Climbing to ${label} ${climb.level}`;
    if (climb.issueKey != null) return { lead: `${to} with`, keys: [climb.issueKey] };
    if (climb.workKeys?.length) return { lead: `${to} with work already on the board:`, keys: climb.workKeys };
    return { lead: `${to}: not filed yet.`, keys: [] };
  }

  if (climb.state === 'waiting') {
    if (climb.place != null) return { lead: `Waiting for a place, ${ordinal(climb.place)} in line.`, keys: [] };
    return climb.reason != null ? { lead: `Waiting. ${climb.reason}`, keys: [] } : null;
  }

  return climb.leftOpen?.length ? { lead: 'Not climbing. Still open from the last climb:', keys: climb.leftOpen } : null;
}

/** Files the ambition for an area's gap. Answers null on success or the refusal. */
export async function writeSlotGoal(id: number): Promise<string | null> {
  try {
    await slotAreaGoal(id);
    return null;
  } catch (err) {
    return message(err);
  }
}
