/* What each issue of a type consumed over a window: its own sessions and every
   descendant's, ranked, with the same sessions drawn along an axis beneath. */

import type { ConsumptionReport, ConsumptionRow, ConsumptionSort, Issue, IssueType, WorkLogEntry } from '../../../types';
import { ISSUE_TYPES } from '../../../types';
import { countOf, numbersOf } from '../filters';
import { get, json, type Route, type RouteContext } from '../router';
import { runsAs } from '../../../lib/wip';
import { hasChildren } from '../cards';
import { categoryAsked, inCategory } from './categoryFilter';
import { childIndexOf, subtreeOf } from './rollup';
import { historyOf } from './workLog';
import { allSessions, inRange, rangeOf, spanOf, totalsOf, type LoggedSession } from './workLogRange';

const DEFAULT_LIMIT = 100;
const MOST_ROWS = 500;
const iso = (at: number): string => new Date(at).toISOString();

function sortOf(value: string | null): ConsumptionSort {
  return value === 'tokens' || value === 'cost' || value === 'time' ? value : 'activity';
}

function typeOf(value: string | null): IssueType | 'all' {
  if (value === 'all') return 'all';
  return ISSUE_TYPES.find((type) => type === value) ?? 'epic';
}

/** What a row ranks by, for each sort. Every one is descending. */
function rankOf(sort: ConsumptionSort, row: ConsumptionRow): number {
  switch (sort) {
    case 'tokens':
      return row.totals.totalTokens;
    case 'cost':
      return row.totals.costUsd;
    case 'time':
      return row.totals.durationMs;
    case 'activity':
      return Date.parse(row.lastSessionAt);
  }
}

function reportOf(ctx: RouteContext): ConsumptionReport {
  const { state, query } = ctx;
  const range = rangeOf(query, state.now);
  const type = typeOf(query.get('type'));
  const sort = sortOf(query.get('sort'));
  const statusIds = numbersOf(query, 'statusId');
  const projectIds = numbersOf(query, 'projectId');
  const category = categoryAsked(query);
  const limit = Math.min(MOST_ROWS, Math.max(1, countOf(query, 'limit', DEFAULT_LIMIT)));

  const index = childIndexOf(state);
  const sessions = allSessions(state).filter(
    (session) => inRange(session, range) && inCategory(session.issue, category),
  );
  const sessionsBelow = (issue: Issue): LoggedSession[] => {
    const keys = new Set(subtreeOf(index, issue).map((below) => below.key));
    return sessions.filter((session) => keys.has(session.issue.key));
  };

  const candidates = state.issues.filter(
    (issue) =>
      (type === 'all' || (type === 'epic' ? runsAs(issue.type, hasChildren(state, issue)) === 'epic' : issue.type === type)) &&
      (statusIds.length === 0 || statusIds.includes(issue.statusId)) &&
      (projectIds.length === 0 || projectIds.includes(issue.projectId)),
  );
  const matchedIssues = candidates.flatMap((issue) => {
    const found = sessionsBelow(issue);
    return found.length === 0 ? [] : [{ issue, found }];
  });

  const matchedKeys = new Set(matchedIssues.map(({ issue }) => issue.key));
  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));
  const rowAbove = (issue: Issue): string | null => {
    const seen = new Set<string>();
    let at = issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey);
    while (at !== undefined && !seen.has(at.key)) {
      if (matchedKeys.has(at.key)) return at.key;
      seen.add(at.key);
      at = at.parentKey === null ? undefined : byKeyMap.get(at.parentKey);
    }
    return null;
  };

  const rows: ConsumptionRow[] = matchedIssues.map(({ issue, found }) => {
    const { firstSessionAt, lastSessionAt } = spanOf(found);
    return {
      key: issue.key,
      title: issue.title,
      type: issue.type,
      projectKey: issue.projectKey,
      statusId: issue.statusId,
      parentKey: rowAbove(issue),
      totals: totalsOf(found.map((session) => session.entry)),
      firstSessionAt: firstSessionAt ?? iso(range.from),
      lastSessionAt: lastSessionAt ?? iso(range.from),
    };
  });
  rows.sort(
    (a, b) =>
      rankOf(sort, b) - rankOf(sort, a) ||
      Date.parse(b.lastSessionAt) - Date.parse(a.lastSessionAt) ||
      a.key.localeCompare(b.key, undefined, { numeric: true }),
  );

  // Each session once, however many of the matched issues sit above it.
  const everySession = new Map<number, LoggedSession>();
  for (const { found } of matchedIssues) for (const session of found) everySession.set(session.entry.id, session);
  const entries: WorkLogEntry[] = [...everySession.values()].map((session) => session.entry);
  const { firstSessionAt, lastSessionAt } = spanOf([...everySession.values()]);

  return {
    from: iso(range.from),
    to: iso(range.to),
    type,
    sort,
    limit,
    matched: rows.length,
    totals: totalsOf(entries),
    firstSessionAt,
    lastSessionAt,
    rows: rows.slice(0, limit),
    history: historyOf(ctx),
  };
}

export const routes: Route[] = [get('/api/reports/consumption', (ctx) => json(reportOf(ctx)))];
