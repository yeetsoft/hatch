/* The words the readiness file says that the page does not: a name with the area above it, a goal in a line, the work
   behind a capability, and what moved in sentences. Plain functions, so they are tested without a DOM. */

import { goalDay } from './readiness';
import { goalCaption, goalState } from './readinessGoal';
import type { LevelLabel } from './readinessLadder';
import { movementOf } from './readinessSince';
import type { ReadinessArea, ReadinessGoal } from '../types';

/** An area named for outside the chart, where the one above it is not in sight: `Alerts › Email alerts`. */
export function fullName(area: Pick<ReadinessArea, 'name' | 'parentId'>, byId: ReadonlyMap<number, Pick<ReadinessArea, 'name'>>): string {
  const parent = area.parentId === null ? undefined : byId.get(area.parentId);

  return parent ? `${parent.name} › ${area.name}` : area.name;
}

/** The areas by id, for `fullName`. */
export const areasById = (areas: readonly ReadinessArea[]): Map<number, ReadinessArea> => new Map(areas.map((a) => [a.id, a]));

/** A goal in one line: `TRL 8 Complete and qualified by 15 Jan 2027`, with no day where none is set. */
export function goalLine(goal: Pick<ReadinessGoal, 'level' | 'levelName' | 'by'>, label: LevelLabel = 'TRL'): string {
  return `${label} ${goal.level} ${goal.levelName}${goal.by === null ? '' : ` by ${goalDay(goal.by, true)}`}`;
}

/** What a goal says in words where it is not still to reach: `met` or `past its date`, else null. */
export function goalStateWords(goal: Pick<ReadinessGoal, 'met' | 'pastDate'>): string | null {
  const state = goalState(goal);

  return state === 'met' ? 'met' : state === 'past' ? 'past its date' : null;
}

/** The goal's label over its bar: `Goal · 15 Jan`, and `· met` or `· past its date` after it, so a printed row says
    in words what its colour would say. */
export function goalMark(goal: Pick<ReadinessGoal, 'by' | 'met' | 'pastDate'>): string {
  const words = goalStateWords(goal);

  return words === null ? goalCaption(goal) : `${goalCaption(goal)} · ${words}`;
}

/** The work behind a capability, from its stage: planned, being built, in review, else not started. */
export function workWords(stage: string): string {
  switch (stage) {
    case 'planned':
      return 'planned';
    case 'building':
      return 'being built';
    case 'in_review':
      return 'in review';
    default:
      return 'not started';
  }
}

/** A line for each area whose level changed, in the order given: `Email Ingest rose from 5 to 6 on 20 Dec`. An area
    under another is named with the one above it first. */
export function movedLines(areas: readonly ReadinessArea[], now: Date, offsetMinutes: number): string[] {
  const byId = areasById(areas);
  const lines: string[] = [];

  for (const area of areas) {
    const moved = movementOf(area, now, offsetMinutes);
    if (moved === null || area.level === null) continue;

    lines.push(`${fullName(area, byId)} ${moved.direction === 'up' ? 'rose' : 'fell'} from ${moved.from} to ${area.level} on ${moved.day}`);
  }

  return lines;
}
