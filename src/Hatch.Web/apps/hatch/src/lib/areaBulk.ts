/* What the toolbar over the Steer list says and does: the presses a selection allows, the one line that previews a
   write, the four writes and the outcome each one answers in. The calls are the sibling epics' own routes; nothing here
   touches React or the DOM. */

import { getProjectAreas, orderAreas, postAreaShape, postPitchVerdictBatch, putAreaGoals } from '../api/client';
import { message } from './errors';
import { rowKey } from './areaSelection';
import type { SelectionKind } from './areaSelection';
import { labelOfRow } from './readinessSteer';
import { moneyPhrase } from './workLog';
import type { Area, ReadinessAreaProject, ReadinessAreaRow } from '../types';

export type BulkAction = 'goal' | 'wait' | 'shape' | 'decide';
export type VerdictCall = 'yes' | 'yes_design' | 'no';

/** The presses a selection of this kind offers. A mix of areas and proposals offers none. */
export const actionsFor = (kind: SelectionKind): BulkAction[] =>
  kind === 'area' ? ['goal', 'wait', 'shape'] : kind === 'proposal' ? ['decide'] : [];

export const MIXED_WORDS = 'Areas and proposals cannot be changed together. Untick one kind.';

export const ACTION_WORDS: Record<BulkAction, string> = {
  goal: 'Goal',
  wait: 'Wait',
  shape: 'Shape',
  decide: 'Decide',
};

export const VERDICT_WORDS: Record<VerdictCall, string> = { yes: 'Yes', yes_design: 'Yes, with design', no: 'No' };

/** What the person has picked in the form an action opened. */
export type BulkForm =
  | { action: 'goal'; level: number | 'clear' | null; by: string }
  | { action: 'wait' }
  | { action: 'shape' }
  | { action: 'decide'; call: VerdictCall | null };

export const emptyForm = (action: BulkAction): BulkForm =>
  action === 'goal' ? { action, level: null, by: '' } : action === 'decide' ? { action, call: null } : { action };

/** Whether the form picks nothing yet: a goal with no level, a decision with no call. */
export function isEmptyForm(form: BulkForm): boolean {
  if (form.action === 'goal') return form.level === null;
  if (form.action === 'decide') return form.call === null;
  return false;
}

/** What ended up written, in row keys. A failed row stays ticked; `wholeFailure` is a refusal of the call as a whole,
    which leaves every row ticked. */
export interface AreaBulkResult {
  changed: string[];
  unchanged: string[];
  failures: { key: string; sentence: string }[];
  wholeFailure: string | null;
}

const none = (): AreaBulkResult => ({ changed: [], unchanged: [], failures: [], wholeFailure: null });
const refusedWhole = (err: unknown): AreaBulkResult => ({ ...none(), wholeFailure: message(err) });

/** `Aerial’s`, and `Forty areas’` where the name ends in an s. */
const possessive = (name: string): string => (name.endsWith('s') ? `${name}\u2019` : `${name}\u2019s`);

const plural = (n: number, one: string, many: string) => `${n.toLocaleString('en-GB')} ${n === 1 ? one : many}`;

/** The outcome in one line: `3 changed, 2 already so, 1 refused`. */
export function outcomeWords(result: AreaBulkResult): string {
  if (result.wholeFailure !== null) return `Nothing was written: ${result.wholeFailure}`;

  const parts = [
    result.changed.length > 0 && `${result.changed.length.toLocaleString('en-GB')} changed`,
    result.unchanged.length > 0 && `${result.unchanged.length.toLocaleString('en-GB')} already so`,
    result.failures.length > 0 && `${result.failures.length.toLocaleString('en-GB')} refused`,
  ].filter(Boolean);

  return parts.length > 0 ? parts.join(', ') : 'Nothing to write.';
}

// ---- The preview ----

const dollars = (usd: number): string => (usd >= 100 ? `$${Math.round(usd).toLocaleString('en-US')}` : moneyPhrase(usd));

/** The row each ticked key stands for. A key with no row is left out. */
function rowsOf(selected: Iterable<string>, rowsByKey: ReadonlyMap<string, ReadinessAreaRow>): ReadinessAreaRow[] {
  const rows: ReadinessAreaRow[] = [];
  for (const key of selected) {
    const row = rowsByKey.get(key);
    if (row) rows.push(row);
  }
  return rows;
}

/** Waiting for a place in line: the only climb the wait has an order for. */
export const isWaiting = (row: Pick<ReadinessAreaRow, 'climb'>): boolean => row.climb?.state === 'waiting';

/** One line, or a few, saying what Write would do, from the rows on screen and the projects' summaries the same read
    brought. Rough, never a promise: nothing is asked of the server for it. `nameOf` gives a project's name from its key. */
export function previewWords(
  selected: Iterable<string>,
  rowsByKey: ReadonlyMap<string, ReadinessAreaRow>,
  projects: readonly ReadinessAreaProject[],
  form: BulkForm,
  nameOf: (projectKey: string) => string = (key) => key,
): string[] {
  const rows = rowsOf(selected, rowsByKey);

  if (form.action === 'decide') return [plural(rows.length, 'proposal', 'proposals') + ' to decide'];
  if (form.action === 'shape') return [plural(rows.length, 'area', 'areas') + ' asked for their next levels'];

  if (form.action === 'wait') {
    const waiting = rows.filter(isWaiting).length;
    const out = rows.length - waiting;
    const lead = `${plural(waiting, 'area', 'areas')} to move to the front of the wait`;
    return [out > 0 ? `${lead}, ${out.toLocaleString('en-GB')} left out as not waiting` : lead];
  }

  if (form.level === null) return [plural(rows.length, 'area', 'areas')];

  if (form.level === 'clear') {
    const without = rows.filter((r) => !r.goal).length;
    return [`${plural(rows.length, 'area', 'areas')}, ${without.toLocaleString('en-GB')} with no goal to clear`];
  }

  const target = form.level;
  const by = form.by === '' ? null : form.by;
  const already = rows.filter((r) => r.goal?.level === target && (by === null || (r.goal.by ?? null) === by)).length;
  const lines = [`${plural(rows.length, 'area', 'areas')}, ${already.toLocaleString('en-GB')} already at that level`];

  const rough: string[] = [];
  const byProject = new Map<string, ReadinessAreaRow[]>();
  for (const row of rows) byProject.set(row.projectKey, [...(byProject.get(row.projectKey) ?? []), row]);

  for (const [key, there] of byProject) {
    const project = projects.find((p) => p.key.toUpperCase() === key.toUpperCase());
    const ladder = project !== undefined && (project.areasClimbingAtOnce !== undefined || project.levelCosts !== undefined);
    if (!ladder) continue;

    const name = nameOf(key);
    const rising = there.filter((r) => target > (r.goal?.level ?? 0) && target > (r.level ?? 0)).length;
    if (rising === 0) continue;

    if (project.areasClimbingAtOnce !== undefined) {
      const free = Math.max(0, project.areasClimbingAtOnce - (project.areasClimbing ?? 0));
      const wait = Math.max(0, rising - free);
      const room = `${free.toLocaleString('en-GB')} of ${project.areasClimbingAtOnce.toLocaleString('en-GB')} free now`;
      rough.push(
        wait > 0
          ? `${wait.toLocaleString('en-GB')} would wait for ${possessive(name)} climbing limit (${room})`
          : `None would wait for ${possessive(name)} climbing limit (${room})`,
      );
    }

    const cost = project.levelCosts?.find((c) => c.level === target);
    rough.push(
      cost
        ? `${possessive(name)} Level ${target} has cost a median ${dollars(cost.medianUsd)} over ${plural(cost.areas, 'area', 'areas')} lately`
        : `${possessive(name)} Level ${target} has not been reached there yet`,
    );
  }

  return rough.length > 0 ? [...lines, ...rough, 'These are rough guides, not promises.'] : lines;
}

/** The sentence beside a Write the cap rules out. */
export const overCapWords = (selected: number, cap: number): string =>
  `${selected.toLocaleString('en-GB')} are ticked and this takes at most ${cap.toLocaleString('en-GB')} at once. Untick some, or narrow the list first.`;

/** The word before a goal's level in the form: `Level` where any ticked area is in a project with a ladder. */
export const levelLabel = (rows: readonly ReadinessAreaRow[]): 'Level' | 'TRL' =>
  rows.some((r) => labelOfRow(r) === 'Level') ? 'Level' : 'TRL';

// ---- The writes ----

/** Raises, lowers, dates or clears one shared goal for every area, in one call. Level null clears. */
export async function applyGoal(
  ids: readonly number[],
  level: number | null,
  by: string | null,
  call: typeof putAreaGoals = putAreaGoals,
): Promise<AreaBulkResult> {
  try {
    const answer = await call({ areaIds: [...ids], level, by: level === null ? null : by });
    return {
      changed: answer.changed.map((id) => `area:${id}`),
      unchanged: answer.unchanged.map((id) => `area:${id}`),
      failures: answer.failures.map((f) => ({ key: `area:${f.areaId}`, sentence: f.reason })),
      wholeFailure: null,
    };
  } catch (err) {
    return refusedWhole(err);
  }
}

/** A project's id from its key, or undefined. */
export type ProjectIdOf = (projectKey: string) => number | undefined;

export const projectIdOf =
  (projects: readonly ReadinessAreaProject[]): ProjectIdOf =>
  (key) =>
    projects.find((p) => p.key.toUpperCase() === key.toUpperCase())?.id;

/** Groups the rows by project key, in the order met. */
function byProject(rows: readonly ReadinessAreaRow[]): Map<string, ReadinessAreaRow[]> {
  const groups = new Map<string, ReadinessAreaRow[]>();
  for (const row of rows) groups.set(row.projectKey, [...(groups.get(row.projectKey) ?? []), row]);
  return groups;
}

const unknownProject = (row: ReadinessAreaRow) => ({
  key: rowKey(row),
  sentence: `${row.name} is in ${row.projectKey}, which this page has not read yet. Read the list again.`,
});

export interface WaitCalls {
  getProjectAreas: typeof getProjectAreas;
  orderAreas: typeof orderAreas;
}

/** Moves each ticked area to the front of its own siblings (the same project and parent), in their relative order, the
    rest after in theirs. An area with no waiting climb is left out and refused in a sentence of our own: the route has no
    refusal for one. */
export async function applyWait(
  ticked: readonly ReadinessAreaRow[],
  idOf: ProjectIdOf,
  calls: WaitCalls = { getProjectAreas, orderAreas },
): Promise<AreaBulkResult> {
  const result = none();
  const groups = new Map<string, ReadinessAreaRow[]>();

  for (const row of ticked) {
    if (!isWaiting(row)) {
      result.failures.push({ key: rowKey(row), sentence: `${row.name} is not waiting to climb, so it has no place in the wait.` });
      continue;
    }
    const group = `${row.projectKey}\u0000${row.parentId ?? ''}`;
    groups.set(group, [...(groups.get(group) ?? []), row]);
  }

  for (const rows of groups.values()) {
    const { projectKey, parentId } = rows[0];
    const projectId = idOf(projectKey);
    if (projectId === undefined) {
      result.failures.push(...rows.map(unknownProject));
      continue;
    }

    try {
      const siblings = siblingsOf(await calls.getProjectAreas(projectId), parentId ?? null);
      const ticks = new Set(rows.map((r) => r.id));
      const ids = [...siblings.filter((a) => ticks.has(a.id)), ...siblings.filter((a) => !ticks.has(a.id))].map((a) => a.id);
      const was = siblings.map((a) => a.id);
      const moved = new Set(ids.filter((id, i) => was[i] !== id));

      for (const row of rows) {
        if (!was.includes(row.id)) {
          result.failures.push({ key: rowKey(row), sentence: `${row.name} is no longer under the same area, so it was not moved.` });
        }
      }
      if (moved.size > 0) await calls.orderAreas(projectId, { parentId: parentId ?? null, ids });

      for (const row of rows) {
        if (!was.includes(row.id)) continue;
        (moved.has(row.id) ? result.changed : result.unchanged).push(rowKey(row));
      }
    } catch (err) {
      result.failures.push(...rows.map((row) => ({ key: rowKey(row), sentence: message(err) })));
    }
  }

  return result;
}

/** The areas under one parent (null for the top level), in the order the project holds them. */
function siblingsOf(areas: readonly Area[], parentId: number | null): Area[] {
  return areas.filter((a) => (a.parentId ?? null) === parentId).sort((a, b) => a.position - b.position);
}

export interface ShapeCalls {
  postAreaShape: typeof postAreaShape;
}

/** Asks for the next levels of the ticked areas, one call for each project. Filed and waiting count as changed, already
    in flight as unchanged, and a refusal keeps the server's own sentence. */
export async function applyShape(
  ticked: readonly ReadinessAreaRow[],
  idOf: ProjectIdOf,
  calls: ShapeCalls = { postAreaShape },
): Promise<AreaBulkResult> {
  const result = none();

  for (const rows of byProject(ticked).values()) {
    const projectId = idOf(rows[0].projectKey);
    if (projectId === undefined) {
      result.failures.push(...rows.map(unknownProject));
      continue;
    }

    try {
      const outcomes = await calls.postAreaShape(
        projectId,
        rows.map((r) => r.id),
      );

      for (const row of rows) {
        const outcome = outcomes.find((o) => o.areaId === row.id);
        if (!outcome) result.failures.push({ key: rowKey(row), sentence: `${row.name} was not answered.` });
        else if (outcome.outcome === 'already') result.unchanged.push(rowKey(row));
        else if (outcome.outcome === 'refused') {
          result.failures.push({ key: rowKey(row), sentence: outcome.sentence ?? `${row.name} was refused.` });
        } else result.changed.push(rowKey(row));
      }
    } catch (err) {
      result.failures.push(...rows.map((row) => ({ key: rowKey(row), sentence: message(err) })));
    }
  }

  return result;
}

/** Decides every ticked proposal one way, in one call. All or nothing: a refusal is one line for the whole batch, and a
    success changed every one. A proposal row's id is its pitch id. */
export async function applyVerdict(
  ticked: readonly ReadinessAreaRow[],
  call: VerdictCall,
  send: typeof postPitchVerdictBatch = postPitchVerdictBatch,
): Promise<AreaBulkResult> {
  try {
    await send(ticked.map((row) => ({ pitchId: row.id, call })));
    return { ...none(), changed: ticked.map(rowKey) };
  } catch (err) {
    return refusedWhole(err);
  }
}

/** The keys left ticked once a write answered: the failed rows, and every row where the whole call was refused. */
export function keptAfter(selected: ReadonlySet<string>, result: AreaBulkResult): Set<string> {
  if (result.wholeFailure !== null) return new Set(selected);
  const failed = new Set(result.failures.map((f) => f.key));
  return new Set([...selected].filter((key) => failed.has(key)));
}
