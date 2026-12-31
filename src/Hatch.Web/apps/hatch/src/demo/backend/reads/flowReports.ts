/* The timeline and the cumulative flow: the same stays, drawn two ways. */

import type { CumulativeFlow, CumulativeFlowPoint, Issue, Timeline, TimelineEntry, TimelineSegment } from '../../../types';
import { runsAs } from '../../../lib/wip';
import { cardOf, hasChildren } from '../cards';
import { numbersOf } from '../filters';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { columnsOf } from './columns';
import { categoryAsked, inCategory } from './categoryFilter';
import { childIndexOf, type ChildIndex } from './rollup';
import { activeColumns, allStaysOf, holds, numberOfKey, type Stay } from './stays';

const MINUTE = 60_000;
const DAY = 86_400_000;
const iso = (at: number): string => new Date(at).toISOString();

/** A time off the query, or `fallback` where it names none. */
function timeOf(query: URLSearchParams, name: string, fallback: number): number {
  const at = Date.parse(query.get(name) ?? '');
  return Number.isNaN(at) ? fallback : at;
}

function byRank(a: Issue, b: Issue): number {
  return a.rank - b.rank || numberOfKey(a.key) - numberOfKey(b.key);
}

/** The stays of an issue in an active column, clipped to the range; `to` is
    null where the stay goes on past the range's end. */
function segmentsOf(stays: Stay[], active: Set<number>, from: number, to: number): TimelineSegment[] {
  const segments: TimelineSegment[] = [];
  for (const stay of stays) {
    if (!active.has(stay.statusId)) continue;
    const start = Math.max(stay.from, from);
    const end = stay.to === null ? Infinity : Math.min(stay.to, to);
    if (start >= end || start >= to) continue;
    segments.push({ statusId: stay.statusId, from: iso(start), to: stay.to !== null && stay.to <= to ? iso(stay.to) : null });
  }
  return segments;
}

function timelineOf(state: DemoState, query: URLSearchParams): Timeline {
  const to = timeOf(query, 'to', state.now.getTime());
  const from = timeOf(query, 'from', to - 90 * DAY);
  const projectIds = numbersOf(query, 'projectId');
  const createdBy = query.get('createdBy');
  const index: ChildIndex = childIndexOf(state);
  const active = activeColumns(state);
  const stays = allStaysOf(state);
  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));

  const entryOf = (issue: Issue): TimelineEntry | null => {
    const children = [...(index.get(issue.key) ?? [])]
      .sort(byRank)
      .map(entryOf)
      .filter((child): child is TimelineEntry => child !== null);
    const segments = segmentsOf(stays.get(issue.key) ?? [], active, from, to);
    if (segments.length === 0 && children.length === 0) return null;
    return {
      issue: cardOf(state, issue),
      createdBy: issue.createdBy,
      isLeaf: (index.get(issue.key) ?? []).length === 0,
      segments,
      children,
    };
  };

  const parentOf = (issue: Issue): Issue | undefined => (issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey));
  const inScope = (issue: Issue): boolean => projectIds.length === 0 || projectIds.includes(issue.projectId);

  // An epic is one by type, or a work ticket with children.
  const isEpic = (issue: Issue | undefined): boolean => issue !== undefined && runsAs(issue.type, hasChildren(state, issue)) === 'epic';

  // A top-level epic is listed only for a stretch of its own.
  const epicRoots = state.issues
    .filter((issue) => isEpic(issue) && !isEpic(parentOf(issue)) && inScope(issue))
    .map((issue) => ({ issue, entry: entryOf(issue) }))
    .filter((root): root is { issue: Issue; entry: TimelineEntry } => root.entry !== null && root.entry.segments.length > 0);
  const looseRoots = state.issues
    .filter((issue) => !isEpic(issue) && issue.parentKey === null && inScope(issue))
    .sort(byRank)
    .map((issue) => ({ issue, entry: entryOf(issue) }))
    .filter((root): root is { issue: Issue; entry: TimelineEntry } => root.entry !== null);

  const creators = [...new Set([...epicRoots, ...looseRoots].map((root) => root.issue.createdBy).filter((name) => name !== ''))].sort();
  const wanted = (root: { issue: Issue }): boolean => createdBy === null || createdBy === '' || root.issue.createdBy === createdBy;

  const startOf = (entry: TimelineEntry): number => Date.parse(entry.segments[0].from);
  const epics = epicRoots
    .filter(wanted)
    .sort(
      (a, b) =>
        startOf(a.entry) - startOf(b.entry) ||
        a.issue.projectKey.localeCompare(b.issue.projectKey) ||
        numberOfKey(a.issue.key) - numberOfKey(b.issue.key),
    )
    .map((root) => root.entry);

  const loose = looseRoots.filter(wanted);
  return { from: iso(from), to: iso(to), epics, other: otherOf(state, loose), creators, unresolved: 0 };
}

/** Every segment at or below `entry`. */
function segmentsBelow(entry: TimelineEntry): TimelineSegment[] {
  return [...entry.segments, ...entry.children.flatMap(segmentsBelow)];
}

/** The work under no epic as one entry, its stretches one hull; null where there is none. */
function otherOf(state: DemoState, loose: { issue: Issue; entry: TimelineEntry }[]): TimelineEntry | null {
  if (loose.length === 0) return null;
  const segments = loose.flatMap((root) => segmentsBelow(root.entry));
  if (segments.length === 0) return null;
  const earliest = segments.reduce((best, segment) => (Date.parse(segment.from) < Date.parse(best.from) ? segment : best));
  const open = segments.some((segment) => segment.to === null);
  const latest = Math.max(...segments.map((segment) => Date.parse(segment.to ?? segment.from)));
  const first = loose[0].issue;
  return {
    issue: {
      ...cardOf(state, first),
      key: 'other',
      type: 'epic',
      title: 'Other',
      statusId: 0,
      projectKey: '',
      parentKey: null,
      claim: null,
      assignee: null,
      readyAt: null,
      dueAt: null,
      closedAt: null,
      pullRequestUrl: null,
    },
    createdBy: '',
    isLeaf: false,
    segments: [{ statusId: earliest.statusId, from: earliest.from, to: open ? null : iso(latest) }],
    children: loose.map((root) => root.entry),
  };
}

/** The grid sizes, finest first, in minutes. */
const LADDER = [1, 5, 15, 30, 60, 180, 360, 720, 1440, 10080];
const POINT_BUDGET = 1000;

function cumulativeFlowOf(state: DemoState, query: URLSearchParams): CumulativeFlow {
  const now = state.now.getTime();
  const end = Math.min(timeOf(query, 'to', now), now);
  const asked = timeOf(query, 'from', end - 90 * DAY);

  const wantedKeys = query.getAll('project').map((key) => key.toLowerCase());
  const projects = [...new Set([state.project.key, ...state.issues.map((issue) => issue.projectKey)])]
    .filter((key) => wantedKeys.length === 0 || wantedKeys.includes(key.toLowerCase()))
    .sort((a, b) => a.localeCompare(b));
  const columns = columnsOf(state)
    .filter((status) => !status.isDeferred)
    .map((status) => status.id);

  const category = categoryAsked(query);
  const scoped = state.issues.filter((issue) => projects.includes(issue.projectKey) && inCategory(issue, category));
  const empty: CumulativeFlow = { from: iso(asked), to: iso(end), stepMinutes: LADDER[0], columns, projects, points: [], unresolved: 0 };
  if (scoped.length === 0) return empty;

  const start = Math.max(asked, Math.min(...scoped.map((issue) => Date.parse(issue.createdAt))));
  const stays = allStaysOf(state);
  const span = Math.max(0, end - start);
  const stepMinutes = LADDER.find((step) => Math.ceil(span / (step * MINUTE)) + 1 <= POINT_BUDGET) ?? LADDER[LADDER.length - 1];

  const instants: number[] = [];
  if (start <= end) {
    for (let at = start; at < end; at += stepMinutes * MINUTE) instants.push(at);
    instants.push(end);
  }

  const points: CumulativeFlowPoint[] = instants.map((at) => {
    const counts = columns.map(() => 0);
    const projectCounts = projects.map(() => 0);
    for (const issue of scoped) {
      const stay = (stays.get(issue.key) ?? []).find((candidate) => holds(candidate, at));
      if (stay === undefined) continue;
      const column = columns.indexOf(stay.statusId);
      if (column < 0) continue;
      counts[column] += 1;
      projectCounts[projects.indexOf(issue.projectKey)] += 1;
    }
    return { at: iso(at), counts, projectCounts };
  });
  return { from: iso(start), to: iso(end), stepMinutes, columns, projects, points, unresolved: 0 };
}

export const routes: Route[] = [
  get('/api/reports/timeline', ({ state, query }) => json(timelineOf(state, query))),
  get('/api/reports/cumulative-flow', ({ state, query }) => json(cumulativeFlowOf(state, query))),
];
