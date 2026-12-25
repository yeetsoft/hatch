/* Which rows of the Steer list are ticked, and how a press adds to them. Nothing here touches React or the DOM, and
   every function returns a new Set rather than changing the one it was given. */

import { getReadinessAreas } from '../api/client';
import { appendPage, mergeProjects } from './readinessSteer';
import type { SteerList } from './readinessSteer';
import type { ReadinessAreaProject, ReadinessAreaRow } from '../types';

/** The most rows Goal, Wait and Shape take at once: the goals route's own cap, used for all three for one number. */
export const SELECT_CAP = 500;
/** The most proposals one batch of verdicts holds. */
export const VERDICT_CAP = 100;

/** What the ticked rows are. A mix has no action. */
export type SelectionKind = 'area' | 'proposal' | 'mixed' | 'none';

/** The key of a ticked row, `area:41` or `proposal:9`: the two id spaces can collide. */
export const rowKey = (row: Pick<ReadinessAreaRow, 'kind' | 'id'>): string => `${row.kind}:${row.id}`;

/** A row a tick can be put on. A heading has no goal, climb or shaping of its own. */
export const isSelectable = (row: Pick<ReadinessAreaRow, 'heading'>): boolean => row.heading !== true;

export function toggleOne(selected: ReadonlySet<string>, key: string): Set<string> {
  const next = new Set(selected);
  if (!next.delete(key)) next.add(key);
  return next;
}

/** `selected` with every key between `from` and `to` in `keys` (the rows now drawn, headings left out) added, whichever
    is first. Where either is not drawn, the one that is is ticked alone. */
export function toggleRun(selected: ReadonlySet<string>, keys: readonly string[], from: string, to: string): Set<string> {
  const a = keys.indexOf(from);
  const b = keys.indexOf(to);
  const next = new Set(selected);

  if (a < 0 || b < 0) {
    next.add(to);
    return next;
  }

  for (const key of keys.slice(Math.min(a, b), Math.max(a, b) + 1)) next.add(key);
  return next;
}

/** `selected` with every key in `keys` added. */
export function selectLoaded(selected: ReadonlySet<string>, keys: readonly string[]): Set<string> {
  const next = new Set(selected);
  for (const key of keys) next.add(key);
  return next;
}

export const clear = (): Set<string> => new Set();

/** What the ticked rows are, by the kind of each row `rowsByKey` knows. A key it does not know counts as an area. */
export function selectionKind(
  selected: ReadonlySet<string>,
  rowsByKey: ReadonlyMap<string, Pick<ReadinessAreaRow, 'kind'>>,
): SelectionKind {
  let areas = 0;
  let proposals = 0;

  for (const key of selected) {
    if ((rowsByKey.get(key)?.kind ?? 'area') === 'proposal') proposals++;
    else areas++;
  }

  if (areas > 0 && proposals > 0) return 'mixed';
  if (proposals > 0) return 'proposal';
  return areas > 0 ? 'area' : 'none';
}

/** `1 selected`, `40 selected`. */
export const countWords = (n: number): string => `${n.toLocaleString('en-GB')} selected`;

/** The most ticked rows the kind's action takes at once: proposals are decided a hundred at a time, areas five hundred. */
export const capFor = (kind: SelectionKind): number => (kind === 'proposal' ? VERDICT_CAP : SELECT_CAP);

/** What the list is asking for now: the one project the server is asked about, and the keys the rows are narrowed to.
    The filter, search and order are handed on as the query string. */
export interface SteerAsk {
  projectId: number | undefined;
  keys: readonly string[];
  /** The narrowing and order as the read's query string, `viewQuery(view)`; empty for none. */
  query?: string;
}

/** The most rows one page may hold, which the server also caps at. */
export const EVERY_MATCH_PAGE = 200;

export interface EveryMatch {
  /** The rows to tick, headings left out, in the order read. */
  rows: ReadinessAreaRow[];
  projects: ReadinessAreaProject[];
  /** Every row the narrowing matches, from the server. */
  total: number;
  /** Reading stopped over `cap`, so the rows are not every one. */
  capped: boolean;
}

/** Reads the pages of what the list is asking for until every row is collected or more than `cap` are, then stops: past
    the cap nothing could be written, so nothing more is read. `fetchPage` is `getReadinessAreas` for the ask. */
export async function selectEveryMatch(
  ask: SteerAsk,
  cap: number,
  fetchPage: (offset: number, limit: number) => ReturnType<typeof getReadinessAreas> = (offset, limit) =>
    getReadinessAreas(ask.projectId, offset, limit, ask.query ?? ''),
): Promise<EveryMatch> {
  let held: SteerList | null = null;
  let projects: ReadinessAreaProject[] = [];

  for (;;) {
    const page = await fetchPage(held?.received ?? 0, EVERY_MATCH_PAGE);
    held = appendPage(held, page, ask.keys);
    projects = mergeProjects(projects, page.projects);

    const rows = held.rows.filter(isSelectable);
    if (held.done) return { rows, projects, total: held.total, capped: false };
    if (rows.length > cap) return { rows, projects, total: held.total, capped: true };
  }
}

/** The sentence under the toolbar where every match was too many to read. */
export const cappedWords = (cap: number): string =>
  `More than ${cap.toLocaleString('en-GB')} areas match, so the first ones are ticked. Narrow the list first.`;
