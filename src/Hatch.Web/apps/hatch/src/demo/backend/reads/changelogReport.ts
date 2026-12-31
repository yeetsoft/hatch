/* The closed epics of a window, bucketed, with the work beneath each, and the
   loose work that closed beside them. */

import type { ChangelogReport, ChangelogReportBucket, ChangelogReportEntry, ChangelogReportGroup, Issue } from '../../../types';
import { runsAs } from '../../../lib/wip';
import { cardOf, hasChildren } from '../cards';
import { numbersOf } from '../filters';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { childIndexOf, subtreeOf } from './rollup';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const iso = (at: number): string => new Date(at).toISOString();

type Size = 'hour' | 'day' | 'week' | 'month';

function sizeOf(value: string | null): Size {
  return value === 'hour' || value === 'day' || value === 'week' || value === 'month' ? value : 'week';
}

function timeOf(query: URLSearchParams, name: string, fallback: number): number {
  const at = Date.parse(query.get(name) ?? '');
  return Number.isNaN(at) ? fallback : at;
}

/** The bucket holding `at`, on the reader's wall clock `offset` minutes east of UTC. A week starts on Monday. */
function bucketOf(at: number, size: Size, offset: number): { start: number; end: number } {
  const shift = offset * MINUTE;
  const local = at + shift;
  if (size === 'hour' || size === 'day') {
    const step = size === 'hour' ? HOUR : DAY;
    const start = Math.floor(local / step) * step;
    return { start: start - shift, end: start + step - shift };
  }
  if (size === 'week') {
    // 1970-01-01 was a Thursday; the Monday before it was four days earlier.
    const origin = -4 * DAY;
    const start = origin + Math.floor((local - origin) / (7 * DAY)) * 7 * DAY;
    return { start: start - shift, end: start + 7 * DAY - shift };
  }
  const date = new Date(local);
  const start = Date.UTC(date.getUTCFullYear(), date.getUTCMonth(), 1);
  const end = Date.UTC(date.getUTCFullYear(), date.getUTCMonth() + 1, 1);
  return { start: start - shift, end: end - shift };
}

function entryOf(issue: Issue): ChangelogReportEntry {
  return {
    key: issue.key,
    title: issue.title,
    type: issue.type,
    projectKey: issue.projectKey,
    releaseNote: issue.releaseNote,
    closedAt: issue.closedAt ?? '',
    priority: issue.priority,
  };
}

function reportOf(state: DemoState, query: URLSearchParams): ChangelogReport {
  const to = timeOf(query, 'to', state.now.getTime());
  const from = timeOf(query, 'from', to - 90 * DAY);
  const size = sizeOf(query.get('bucket'));
  const level = query.get('level') === 'story' ? 'story' : 'epic';
  const loose = query.get('loose') === 'true';
  const offsetRaw = Number(query.get('offsetMinutes'));
  const offset = Number.isFinite(offsetRaw) ? Math.trunc(offsetRaw) : 0;
  const projectIds = numbersOf(query, 'projectId');

  const index = childIndexOf(state);
  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));
  const inScope = (issue: Issue): boolean => projectIds.length === 0 || projectIds.includes(issue.projectId);
  const closedAt = (issue: Issue): number | null => {
    const at = issue.closedAt === null || issue.closedAt === undefined ? NaN : Date.parse(issue.closedAt);
    return Number.isNaN(at) ? null : at;
  };
  const closedIn = (issue: Issue): boolean => {
    const at = closedAt(issue);
    return at !== null && at >= from && at < to;
  };
  const parentOf = (issue: Issue): Issue | undefined => (issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey));
  // What the board runs the issue as: a work ticket is an epic with children and a story with none.
  const runs = (issue: Issue): string => runsAs(issue.type, hasChildren(state, issue));
  const epicAbove = (issue: Issue): Issue | null => {
    const seen = new Set<string>();
    let at = parentOf(issue);
    while (at !== undefined && !seen.has(at.key)) {
      if (at.type === 'epic' || at.type === 'work') return at;
      seen.add(at.key);
      at = parentOf(at);
    }
    return null;
  };

  const buckets = new Map<number, { start: number; end: number; groups: Map<string, ChangelogReportGroup>; loose: Issue[] }>();
  const bucketFor = (at: number) => {
    const span = bucketOf(at, size, offset);
    const held = buckets.get(span.start) ?? { ...span, groups: new Map<string, ChangelogReportGroup>(), loose: [] };
    buckets.set(span.start, held);
    return held;
  };
  const groupFor = (at: number, epic: Issue, closedHere: boolean): ChangelogReportGroup => {
    const bucket = bucketFor(at);
    const held = bucket.groups.get(epic.key) ?? {
      epic: cardOf(state, epic),
      closedHere,
      descendantCount: subtreeOf(index, epic).length - 1,
      stories: [],
    };
    bucket.groups.set(epic.key, held);
    return held;
  };

  // Epics that closed: the ones with no epic above them.
  for (const epic of state.issues.filter((issue) => runs(issue) === 'epic' && parentOf(issue)?.type !== 'epic' && parentOf(issue)?.type !== 'work' && inScope(issue) && closedIn(issue))) {
    groupFor(closedAt(epic) ?? from, epic, true);
  }

  if (level === 'story') {
    for (const story of state.issues.filter((issue) => runs(issue) === 'story' && inScope(issue) && closedIn(issue))) {
      const epic = epicAbove(story);
      const at = closedAt(story);
      if (epic === null || at === null) continue;
      const bucket = bucketFor(at);
      const group = groupFor(at, epic, false);
      // A group made for a story alone says so; one the epic closed into says it closed here.
      const epicAt = closedAt(epic);
      group.closedHere = epicAt !== null && epicAt >= bucket.start && epicAt < bucket.end;
      group.stories.push(entryOf(story));
    }
  }

  if (loose && level === 'epic') {
    for (const issue of state.issues.filter((candidate) => inScope(candidate) && closedIn(candidate))) {
      const looseBug = issue.type === 'bug';
      const looseStory = runs(issue) === 'story' && issue.parentKey === null;
      if (looseBug || looseStory) bucketFor(closedAt(issue) ?? from).loose.push(issue);
    }
  }

  const rank = (a: Issue, b: Issue): number => Date.parse(b.closedAt ?? '') - Date.parse(a.closedAt ?? '') || a.key.localeCompare(b.key, undefined, { numeric: true });
  const built: ChangelogReportBucket[] = [...buckets.values()]
    .sort((a, b) => b.start - a.start)
    .map((bucket) => ({
      start: iso(bucket.start),
      end: iso(bucket.end),
      groups: [...bucket.groups.values()]
        .map((group) => ({ ...group, stories: [...group.stories].sort((a, b) => Date.parse(b.closedAt) - Date.parse(a.closedAt) || a.key.localeCompare(b.key, undefined, { numeric: true })) }))
        .sort((a, b) => a.epic.key.localeCompare(b.epic.key, undefined, { numeric: true })),
      loose: [...bucket.loose].sort(rank).map(entryOf),
    }));
  return { from: iso(from), to: iso(to), bucket: size, level, loose, buckets: built };
}

export const routes: Route[] = [get('/api/reports/changelog', ({ state, query }) => json(reportOf(state, query)))];
