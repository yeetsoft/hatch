/* The words and arithmetic of the Readiness page, apart from the components
   that draw it. Nothing here touches React or the DOM, and nothing here asks
   the server: every figure is read from the areas the one read returned. */

import { LOOK_WORDS, STAGES, TOP_LEVEL } from './trl';
import type { DotLook, LookCounts, Stage } from './trl';
import { dayOf } from './ambitionLanes';
import { movedPart } from './readinessSince';
import type { LevelLabel } from './readinessLadder';
import type { ReadinessArea, ReadinessCapability, ReadinessLevel, ReadinessProject } from '../types';

/** How a capability's dot is drawn. The first that is true decides: it holds; it held and no longer does; it waits on
    a person; an open epic serves it; none of those. */
export function lookOf(cap: Pick<ReadinessCapability, 'state' | 'stoppedHoldingAt' | 'waitsOnPerson' | 'stage'>): DotLook {
  if (cap.state === 'holds') return 'delivered';
  if (cap.stoppedHoldingAt !== null) return 'stopped';
  if (cap.waitsOnPerson) return 'waiting';
  if (cap.stage === 'planned' || cap.stage === 'building' || cap.stage === 'in_review') return 'in-progress';
  return 'not-started';
}

/** An area's capabilities counted by the look of their dot, for the bar's label. */
export function countsOf(area: Pick<ReadinessArea, 'capabilities'>): LookCounts {
  const counts: LookCounts = {};
  for (const cap of area.capabilities) {
    const look = lookOf(cap);
    counts[look] = (counts[look] ?? 0) + 1;
  }
  return counts;
}

/** Every area of the projects, in the order the read gave them. */
export const areasOf = (projects: readonly ReadinessProject[]): ReadinessArea[] => projects.flatMap((p) => p.areas);

/** The areas that have a level, wherever they sit. Level 0 counts; a heading, which has none, never does. */
export const counted = (areas: readonly ReadinessArea[]): ReadinessArea[] => areas.filter((a) => a.level !== null);

/** The median level of the counted areas, or null with none. A median between two levels is the .5 between them. */
export function medianOf(areas: readonly ReadinessArea[]): number | null {
  const levels = counted(areas)
    .map((a) => a.level as number)
    .sort((a, b) => a - b);
  if (levels.length === 0) return null;

  const mid = Math.floor(levels.length / 2);
  return levels.length % 2 === 1 ? levels[mid] : (levels[mid - 1] + levels[mid]) / 2;
}

/** A median as a reader sees it: a whole number, or one decimal for a .5. */
export const medianWords = (median: number): string => (Number.isInteger(median) ? String(median) : median.toFixed(1));

/** How many counted areas stand in each stage, by the stage the area says it is in: level 0 sits in Concept. */
export function bandCounts(areas: readonly ReadinessArea[]): Record<Stage['id'], number> {
  const counts = { concept: 0, prototype: 0, beta: 0, live: 0 };
  for (const area of counted(areas)) {
    const stage = STAGES.find((s) => s.word === area.levelStage);
    if (stage) counts[stage.id] += 1;
  }
  return counts;
}

/** How many counted areas stand at each level, 0 to 9. */
export function levelCounts(areas: readonly ReadinessArea[]): number[] {
  const counts = Array.from({ length: TOP_LEVEL + 1 }, () => 0);
  for (const area of counted(areas)) counts[area.level as number] += 1;
  return counts;
}

/** A `YYYY-MM-DD` day as `31 Mar`, or `30 Jun 2027` with `withYear`. Read in UTC, so no zone moves it a day. */
export function goalDay(by: string, withYear = false): string {
  const date = new Date(`${by}T00:00:00Z`);
  if (Number.isNaN(date.getTime())) return by;

  return date.toLocaleDateString('en-GB', {
    day: 'numeric',
    month: 'short',
    ...(withYear ? { year: 'numeric' } : {}),
    timeZone: 'UTC',
  });
}

/** How many goals a set of areas has set, and how many of those are past their day. Every set goal counts, met too. */
export function goalCounts(areas: readonly Pick<ReadinessArea, 'goal'>[]): { set: number; past: number } {
  let set = 0;
  let past = 0;
  for (const { goal } of areas) {
    if (!goal) continue;
    set += 1;
    if (goal.pastDate) past += 1;
  }
  return { set, past };
}

/** A piece of the lead line, with whether it is drawn heavier. */
export interface LeadPart {
  text: string;
  strong?: boolean;
  /** Drawn in the warning ink: what has gone past its day. */
  warn?: boolean;
}

/** `10:42`, the reader's clock. */
const clock = (at: number, offsetMinutes: number): string =>
  new Date(at + offsetMinutes * 60_000).toISOString().slice(11, 16);

/** `today at 10:42` on the reader's day, else `12 Dec at 10:42`. On paper, which is kept and read on another day,
    it is always the day: *read 22 Dec at 10:42*. */
export function readWords(readAt: string, now: Date, offsetMinutes: number, onPaper = false): string {
  const at = Date.parse(readAt);
  const when = clock(at, offsetMinutes);
  if (!onPaper && dayOf(at, offsetMinutes) === dayOf(now.getTime(), offsetMinutes)) return `read today at ${when}`;

  const day = new Date(at + offsetMinutes * 60_000).toLocaleDateString('en-GB', {
    day: 'numeric',
    month: 'short',
    timeZone: 'UTC',
  });
  return `read ${day} at ${when}`;
}

/** The lead line as parts between its dots: *11 areas* on the 1 to 9 TRL scale · median *TRL 5* · *3 goals*, *1 past its date* · 1 moved up since
    7 Dec · read today at 10:42. A part that would count nothing is left out, and what moved is left out with no `since`. */
export function leadParts(
  areas: readonly ReadinessArea[],
  readAt: string,
  now: Date,
  offsetMinutes: number,
  since?: string,
  onPaper = false,
  label: LevelLabel = 'TRL',
): LeadPart[][] {
  const n = counted(areas).length;
  const median = medianOf(areas);
  const parts: LeadPart[][] = [];

  if (n > 0) parts.push([{ text: `${n} ${n === 1 ? 'area' : 'areas'}`, strong: true }, { text: ` on the 1 to ${TOP_LEVEL} ${label === 'TRL' ? 'TRL ' : ''}scale` }]);
  if (median !== null) parts.push([{ text: 'median ' }, { text: `${label} ${medianWords(median)}`, strong: true }]);
  const { set, past } = goalCounts(areas);
  if (set > 0) {
    const goals: LeadPart[] = [{ text: `${set} ${set === 1 ? 'goal' : 'goals'}`, strong: true }];
    if (past > 0) goals.push({ text: ', ' }, { text: `${past} past its date`, warn: true });
    parts.push(goals);
  }
  const moved = since === undefined ? null : movedPart(areas, since, now, offsetMinutes);
  if (moved !== null) parts.push(moved);
  parts.push([{ text: readWords(readAt, now, offsetMinutes, onPaper) }]);

  return parts;
}

/** The lead line as one string, for a test and for a screen reader. */
export const leadLine = (...args: Parameters<typeof leadParts>): string =>
  leadParts(...args)
    .map((segment) => segment.map((p) => p.text).join(''))
    .join(' · ');

/** The areas of a read in scope: every project, or only those whose id is in `ids` (empty means all). */
export const inScope = (projects: readonly ReadinessProject[], ids: readonly number[]): ReadinessProject[] =>
  ids.length === 0 ? [...projects] : projects.filter((p) => ids.includes(p.id));

/** The scale's level `n`, from the read's own words. */
export const levelOf = <L extends ReadinessLevel>(levels: readonly L[], n: number): L | undefined =>
  levels.find((l) => l.level === n);

/** The stage an area says it stands in, or null for a heading. Level 0 is in Concept, as the server says. */
export const stageOfArea = (area: Pick<ReadinessArea, 'levelStage'>): Stage | null =>
  STAGES.find((s) => s.word === area.levelStage) ?? null;

/** What a dot is called to a reader, hover and screen reader alike: the capability's name, its look and the epics
    behind it. "Rate limits per partner, Not started, AER-152". */
export function dotLabel(cap: Pick<ReadinessCapability, 'shortName' | 'state' | 'stoppedHoldingAt' | 'waitsOnPerson' | 'stage' | 'servedBy'>): string {
  return [cap.shortName, LOOK_WORDS[lookOf(cap)], ...cap.servedBy.map((e) => e.key)].join(', ');
}

/** An area's capabilities grouped by the level they sit at, lowest first, each group in the read's order. */
export function dotsByLevel(area: Pick<ReadinessArea, 'capabilities'>): { level: number; caps: ReadinessCapability[] }[] {
  const groups = new Map<number, ReadinessCapability[]>();
  for (const cap of area.capabilities) {
    const level = Math.min(Math.max(cap.level, 1), TOP_LEVEL);
    groups.set(level, [...(groups.get(level) ?? []), cap]);
  }
  return [...groups.entries()].sort(([a], [b]) => a - b).map(([level, caps]) => ({ level, caps }));
}
