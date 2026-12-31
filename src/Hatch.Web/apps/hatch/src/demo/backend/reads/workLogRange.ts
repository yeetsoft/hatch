/* The work log read across every issue: each session joined to its issue, cut
   to a range and a filter, and added up. The three work-log routes share it. */

import type { Issue, WorkLogEntry, WorkLogTotals } from '../../../types';
import { isUnder, numbersOf } from '../filters';
import type { RouteContext } from '../router';
import { categoryAsked, inCategory } from './categoryFilter';
import type { DemoState } from '../state';

const DAY = 86_400_000;

/** A session and the issue it ran against. */
export interface LoggedSession {
  entry: WorkLogEntry;
  issue: Issue;
}

/** What a set of sessions cost. An unpriced session adds nothing to `costUsd` and is counted apart. */
export function totalsOf(entries: WorkLogEntry[]): WorkLogTotals {
  const totals: WorkLogTotals = {
    sessions: entries.length,
    errors: 0,
    inputTokens: 0,
    outputTokens: 0,
    cacheCreationTokens: 0,
    cacheReadTokens: 0,
    totalTokens: 0,
    costUsd: 0,
    unpricedSessions: 0,
    durationMs: 0,
  };
  for (const entry of entries) {
    totals.errors += entry.isError ? 1 : 0;
    totals.inputTokens += entry.inputTokens;
    totals.outputTokens += entry.outputTokens;
    totals.cacheCreationTokens += entry.cacheCreationTokens;
    totals.cacheReadTokens += entry.cacheReadTokens;
    totals.totalTokens += entry.totalTokens;
    totals.durationMs += entry.durationMs;
    if (entry.costUsd === null) totals.unpricedSessions += 1;
    else totals.costUsd += entry.costUsd;
  }
  totals.costUsd = Math.round(totals.costUsd * 100) / 100;
  return totals;
}

/** Every session in the log, joined to its issue. Each is held by exactly one issue's own entries. */
export function allSessions(state: DemoState): LoggedSession[] {
  const byKey = new Map(state.issues.map((issue) => [issue.key, issue]));
  return Object.values(state.workLogs).flatMap((log) =>
    log.entries.flatMap((entry) => {
      const issue = byKey.get(log.key);
      return issue === undefined ? [] : [{ entry, issue }];
    }),
  );
}

/** The sessions the filter keeps, whatever the range: an issue and below, a project, an outcome. */
export function filteredSessions(ctx: RouteContext): LoggedSession[] {
  const { query, state } = ctx;
  const ancestorKey = query.get('ancestorKey');
  const projectIds = numbersOf(query, 'projectId');
  const outcome = query.get('outcome');
  const category = categoryAsked(query);
  return allSessions(state).filter(({ entry, issue }) => {
    if (ancestorKey !== null && issue.key !== ancestorKey && !isUnder(state, issue, ancestorKey)) return false;
    if (projectIds.length > 0 && !projectIds.includes(issue.projectId)) return false;
    if (!inCategory(issue, category)) return false;
    if (outcome !== null && outcome !== '' && (outcome === 'none' ? entry.outcome !== null : entry.outcome !== outcome)) return false;
    return true;
  });
}

/** A range in milliseconds, half-open: `from` is in, `to` is not. */
export interface Range {
  from: number;
  to: number;
}

/** The range the query names, two weeks up to now where it names none. */
export function rangeOf(query: URLSearchParams, now: Date): Range {
  const to = Date.parse(query.get('to') ?? '');
  const end = Number.isNaN(to) ? now.getTime() : to;
  const from = Date.parse(query.get('from') ?? '');
  return { from: Number.isNaN(from) ? end - 14 * DAY : from, to: end };
}

export function inRange(session: LoggedSession, range: Range): boolean {
  const at = Date.parse(session.entry.endedAt);
  return at >= range.from && at < range.to;
}

/** When the first and the last of these sessions ended, or null for both where there are none. */
export function spanOf(sessions: LoggedSession[]): { firstSessionAt: string | null; lastSessionAt: string | null } {
  if (sessions.length === 0) return { firstSessionAt: null, lastSessionAt: null };
  const times = sessions.map((session) => Date.parse(session.entry.endedAt));
  return {
    firstSessionAt: new Date(Math.min(...times)).toISOString(),
    lastSessionAt: new Date(Math.max(...times)).toISOString(),
  };
}
