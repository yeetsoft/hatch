/* The Steer side of the Readiness page: which side the address names, the words a row is drawn in and how the pages of
   the list are put together. Nothing here touches React or the DOM: what can be wrong lives in a function with a test
   beside it. */

import { VIEW, reportView, withView, type AmbitionsMode } from './ambitionReport';
import { agoPhrase } from './claim';
import { goalDay } from './readiness';
import { draftSummary } from './productPage';
import type { LevelLabel } from './readinessLadder';
import { ordinal } from './trains';
import { moneyPhrase } from './workLog';
import type {
  ReadinessAreaList,
  ReadinessAreaProject,
  ReadinessAreaRow,
  ReadinessNumber,
  ReadinessRowCost,
  ReadinessRowStart,
} from '../types';

/** The two sides of the page, as Ambitions has them. */
export type ReadinessMode = AmbitionsMode;

/** What a link to the chart may name without saying `view`: an area, a pace or a since date. */
const CHART_PARAMS = ['area', 'pace', 'since'] as const;

/** The side the address names: the report for `view=report`, or where there is no `view` and the address names
    something only the chart draws. Anything else is Steer. */
export function readinessMode(params: URLSearchParams): ReadinessMode {
  if (params.has(VIEW)) return reportView(params);
  return CHART_PARAMS.some((name) => params.has(name)) ? 'report' : 'steer';
}

/** A copy of `params` naming `mode`. Steer also drops what only the chart reads, which would otherwise open it again. */
export function withReadinessMode(params: URLSearchParams, mode: ReadinessMode): URLSearchParams {
  const next = withView(params, mode);
  if (mode === 'steer') for (const name of CHART_PARAMS) next.delete(name);
  return next;
}

/** Where pressing a row goes: the area on the chart, until products have their own page. */
export const productPath = (id: number): string => `/portfolio?view=report&area=${id}`;

export const HEADING_WORDS = 'Heading, no level of its own';
export const NO_AREA_WORDS = 'No project in scope has an area yet.';
export const WAITS_WORDS = 'Waits on you';

/** The word before a level: a row with a climb is in a project with a ladder. */
export const labelOfRow = (row: Pick<ReadinessAreaRow, 'climb'>): LevelLabel => (row.climb ? 'Level' : 'TRL');

/** `Level 6 Shipped`, or null where the row has no level. */
export function levelWords(row: Pick<ReadinessAreaRow, 'climb' | 'level' | 'levelName'>): string | null {
  if (row.level == null) return null;
  return [labelOfRow(row), row.level, row.levelName].filter((part) => part != null && part !== '').join(' ');
}

/** `Goal: Level 8 by 15 Feb 2027`, with `met` or `past its day` after it, or `No goal set`. */
export function goalWords(row: Pick<ReadinessAreaRow, 'climb' | 'goal'>): string {
  const goal = row.goal;
  if (!goal) return 'No goal set';

  const by = goal.by ? ` by ${goalDay(goal.by, true)}` : '';
  const state = goal.met ? ', met' : goal.pastDate ? ', past its day' : '';

  return `Goal: ${labelOfRow(row)} ${goal.level}${by}${state}`;
}

export interface ClimbWords {
  tone: 'climbing' | 'waiting' | 'rest';
  pill: string;
  /** Said before the keys, or alone where there are none. */
  lead: string | null;
  /** The work in flight, or what the last climb left open: each is drawn as a link. */
  keys: string[];
}

/** A row's climb as a pill and the work behind it, or null where there is no climb to read. A waiting climb's reason is
    not said again where the row already waits on a person for it. */
export function climbWords(row: Pick<ReadinessAreaRow, 'climb' | 'waitsOn'>): ClimbWords | null {
  const climb = row.climb;
  if (!climb) return null;

  if (climb.state === 'climbing') {
    if (climb.level == null) return null;
    const words: ClimbWords = { tone: 'climbing', pill: `Climbing to ${climb.level}`, lead: null, keys: [] };
    if (climb.issueKey != null) return { ...words, keys: [climb.issueKey] };
    if (climb.workKeys?.length) return { ...words, lead: 'on the board:', keys: climb.workKeys };
    return { ...words, lead: 'not filed yet' };
  }

  if (climb.state === 'waiting') {
    if (climb.place != null) {
      return { tone: 'waiting', pill: `Waiting, ${ordinal(climb.place)} in line`, lead: null, keys: [] };
    }
    const reason = climb.reason != null && climb.reason !== row.waitsOn?.why ? climb.reason : null;
    return { tone: 'waiting', pill: 'Waiting', lead: reason, keys: [] };
  }

  const open = climb.leftOpen ?? [];
  return { tone: 'rest', pill: 'At rest', lead: open.length > 0 ? 'still open:' : null, keys: open };
}

/** Where an ask for the next levels stands: its place in line, or its ticket. Null where there is none. */
export function shapingWords(row: Pick<ReadinessAreaRow, 'shaping'>): { lead: string; key: string | null } | null {
  const shaping = row.shaping;
  if (!shaping) return null;
  if (shaping.issueKey != null) return { lead: 'Shaping:', key: shaping.issueKey };
  return shaping.place == null ? null : { lead: `Shaping: ${ordinal(shaping.place)} in line`, key: null };
}

/** `2 drafts at Level 5, 1 at Level 6`: how many drafts an area holds and at which levels, from the row's counts. Null
    where it holds none. */
export function draftWords(row: Pick<ReadinessAreaRow, 'drafts' | 'climb'>): string | null {
  return draftSummary(row.drafts ?? [], labelOfRow(row));
}

export interface ChangeWords {
  text: string;
  tone: 'up' | 'down' | 'flat';
}

/** The change from `before` to `value` in percent, or null where there is no earlier value or it was 0. */
export function changeWords(value: number, before: number | null | undefined, days: number): ChangeWords | null {
  if (before == null || before === 0) return null;

  const percent = Math.round(((value - before) / Math.abs(before)) * 100);
  const tone = percent > 0 ? 'up' : percent < 0 ? 'down' : 'flat';

  return { text: `${percent > 0 ? '+' : ''}${percent}% ${days}d`, tone };
}

/** A number's name and latest value, `visits 1,204`, and its changes over 7 and 28 days. */
export function numberWords(n: ReadinessNumber): { text: string; changes: ChangeWords[] } {
  const changes = [changeWords(n.value, n.sevenDaysBefore, 7), changeWords(n.value, n.twentyEightDaysBefore, 28)];

  return {
    text: `${n.name} ${n.value.toLocaleString('en-GB', { maximumFractionDigits: 4 })}`,
    changes: changes.filter((c): c is ChangeWords => c !== null),
  };
}

/** `$186.40 (3 unpriced)`. */
export function costWords(cost: ReadinessRowCost): string {
  const unpriced = cost.unpricedSessions > 0 ? ` (${cost.unpricedSessions} unpriced)` : '';
  return `${moneyPhrase(cost.spentUsd)}${unpriced}`;
}

export const movedWords = (movedAt: string, now: Date): string => `moved ${agoPhrase(movedAt, now)}`;

export const startWords = (start: ReadinessRowStart, now: Date): string =>
  `${start.key} started \u201c${start.title}\u201d ${agoPhrase(start.at, now)}${start.reason ? `: ${start.reason}` : ''}`;

/** Whether a phone's card has anything behind **More**. */
export function hasMore(row: Pick<ReadinessAreaRow, 'numbers' | 'shaping' | 'startedByAgent' | 'waitsOn' | 'drafts'>): boolean {
  return (row.numbers?.length ?? 0) > 1 || shapingWords(row) !== null || draftWords(row) !== null || !!row.startedByAgent || !!row.waitsOn;
}

/** What has been read of the list. */
export interface SteerList {
  /** The rows kept, in the order read. */
  rows: ReadinessAreaRow[];
  /** Rows the server has sent, kept or not: where the next page starts. */
  received: number;
  total: number;
  /** No page is left to ask for. */
  done: boolean;
  /** Each project a page named, by id, from every page read: what a row's project is worth in cost and climb room. */
  projects: ReadinessAreaProject[];
  /** The pages read. */
  pages: number;
  /** The waiting proposals, as the latest page had them. */
  proposals: ReadinessAreaRow[];
}

/** `held` and `incoming` as one list by id. The later answer of a project stands, as it was read last. */
export function mergeProjects(
  held: readonly ReadinessAreaProject[],
  incoming: readonly ReadinessAreaProject[] | null | undefined,
): ReadinessAreaProject[] {
  const byId = new Map(held.map((p) => [p.id, p] as const));
  for (const project of incoming ?? []) byId.set(project.id, project);
  return [...byId.values()];
}

/** `held` with the next page on its end, keeping only the areas of the projects in `keys` - every one where it is
    empty. A row read twice, where areas moved between two reads, is kept once. An empty page ends the list. */
export function appendPage(held: SteerList | null, page: ReadinessAreaList, keys: readonly string[]): SteerList {
  const wanted = new Set(keys.map((k) => k.toUpperCase()));
  const kept = (row: ReadinessAreaRow) => wanted.size === 0 || wanted.has(row.projectKey.toUpperCase());
  const seen = new Set((held?.rows ?? []).map((r) => r.id));
  const rows = [...(held?.rows ?? [])];

  for (const row of page.rows) {
    if (seen.has(row.id) || !kept(row)) continue;
    seen.add(row.id);
    rows.push(row);
  }

  const received = (held?.received ?? 0) + page.rows.length;

  return {
    rows,
    received,
    total: page.total,
    done: page.rows.length === 0 || received >= page.total,
    projects: mergeProjects(held?.projects ?? [], page.projects),
    pages: (held?.pages ?? 0) + 1,
    proposals: page.proposals.filter(kept),
  };
}

/** The press after the rows: `200 of 1,000 areas · Show more`. Where rows are left out here the server's count is of
    more than the scope, so it is not said. */
export function moreWords(list: Pick<SteerList, 'received' | 'total'>, narrowedHere: boolean): string {
  if (narrowedHere) return 'Show more areas';
  const n = (value: number) => value.toLocaleString('en-GB');
  return `${n(list.received)} of ${n(list.total)} areas · Show more`;
}
