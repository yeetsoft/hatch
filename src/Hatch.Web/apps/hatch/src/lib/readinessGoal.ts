/* An area's goal on the Readiness page: the words it is drawn in and the writes that set, change and clear it, apart
   from the components that draw it - the same split readinessShaping.ts makes, and for the same reason: what can be
   wrong lives in a function with a test beside it.

   Every write answers null on success or the server's own refusal sentence, never throwing. */

import { clearAreaGoal, setAreaGoal } from '../api/client';
import type { ReadinessArea, ReadinessGoal, ReadinessLevel } from '../types';
import { message } from './errors';
import { goalDay } from './readiness';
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
export function goalLevels(levels: readonly ReadinessLevel[], area: Pick<ReadinessArea, 'level'>): ReadinessLevel[] {
  return levels.filter((level) => level.level > (area.level ?? 0) && level.level <= TOP_LEVEL);
}

/** The level a new goal starts on: the one above the area's own, or null at 9, where nothing is left to aim at. */
export function nextGoalLevel(area: Pick<ReadinessArea, 'level'>): number | null {
  const next = (area.level ?? 0) + 1;
  return next > TOP_LEVEL ? null : next;
}

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** The line over the gap: "The gap: 3 capabilities between TRL 5 and 7 that do not hold yet." */
export function gapSentence(level: number, goal: Pick<ReadinessGoal, 'level' | 'gap'>): string {
  if (goal.gap.length === 0) return `No capability between TRL ${level} and ${goal.level} is waiting to hold.`;

  return `The gap: ${plural(goal.gap.length, 'capability', 'capabilities')} between TRL ${level} and ${goal.level} that ${
    goal.gap.length === 1 ? 'does' : 'do'
  } not hold yet.`;
}

/** The line under an unmet goal where nothing is written at its level: it could never be met as things stand. */
export function nothingWrittenSentence(goal: Pick<ReadinessGoal, 'level'>): string {
  const above = goal.level >= TOP_LEVEL ? '' : ' or above';

  return `Nothing is written at TRL ${goal.level}${above}. A goal cannot be met until something is.`;
}

/** The line where an area has no goal: "No goal is set. Billing stands at TRL 4." */
export function noGoalSentence(area: Pick<ReadinessArea, 'name' | 'level'>): string {
  return `No goal is set. ${area.name} stands at TRL ${area.level}.`;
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
