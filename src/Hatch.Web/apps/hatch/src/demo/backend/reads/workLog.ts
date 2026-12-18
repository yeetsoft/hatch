/* The work log across every issue: the sessions ranked, the same sessions along
   a time axis, and the same sessions folded by the playbook they ran under. */

import type {
  SessionSort,
  WorkLogBucket,
  WorkLogByPlaybook,
  WorkLogByPlaybookRow,
  WorkLogHistory,
  WorkLogSession,
  WorkLogSessions,
} from '../../../types';
import { countOf } from '../filters';
import { get, json, type Route, type RouteContext } from '../router';
import { filteredSessions, inRange, rangeOf, spanOf, totalsOf, type LoggedSession, type Range } from './workLogRange';

const HOUR = 3_600_000;
const DAY = 24 * HOUR;
/** The most buckets one read draws; a longer range keeps its newest. */
const MOST_BUCKETS = 400;

function sessionOf({ entry, issue }: LoggedSession): WorkLogSession {
  return {
    id: entry.id,
    sessionId: entry.sessionId,
    agent: entry.agent,
    dispatchModel: entry.dispatchModel,
    modelPlacement: entry.modelPlacement,
    modelDigest: entry.modelDigest,
    issueKey: issue.key,
    issueTitle: issue.title,
    startedAt: entry.startedAt,
    endedAt: entry.endedAt,
    durationMs: entry.durationMs,
    title: entry.title,
    described: entry.described,
    isError: entry.isError,
    turns: entry.turns,
    costUsd: entry.costUsd,
    inputTokens: entry.inputTokens,
    outputTokens: entry.outputTokens,
    cacheCreationTokens: entry.cacheCreationTokens,
    cacheReadTokens: entry.cacheReadTokens,
    totalTokens: entry.totalTokens,
    requests: entry.requests,
    peakContextTokens: entry.peakContextTokens,
    promptChars: entry.promptChars,
    outcome: entry.outcome,
    reason: entry.reason,
  };
}

function isSort(value: string | null): value is SessionSort {
  return value === 'tokens' || value === 'cost' || value === 'ended' || value === 'requests' || value === 'peakContext';
}

/** What a session ranks by, for each sort. Every one is descending. */
function rankOf(sort: SessionSort, session: WorkLogSession): number {
  switch (sort) {
    case 'tokens':
      return session.totalTokens;
    case 'cost':
      return session.costUsd ?? 0;
    case 'requests':
      return session.requests ?? 0;
    case 'peakContext':
      return session.peakContextTokens ?? 0;
    case 'ended':
      return Date.parse(session.endedAt);
  }
}

function ranked(sessions: WorkLogSession[], sort: SessionSort): WorkLogSession[] {
  return [...sessions].sort(
    (a, b) => rankOf(sort, b) - rankOf(sort, a) || Date.parse(b.endedAt) - Date.parse(a.endedAt) || b.id - a.id,
  );
}

function sessionsOf(ctx: RouteContext): WorkLogSessions {
  const { query, state } = ctx;
  const range = rangeOf(query, state.now);
  const population = filteredSessions(ctx);
  const inside = population.filter((session) => inRange(session, range));
  const requested = query.get('sort');
  const sort: SessionSort = isSort(requested) ? requested : 'ended';
  const limit = Math.min(500, Math.max(1, countOf(query, 'limit', 100)));
  const top = countOf(query, 'top', 0);
  const rows = inside.map(sessionOf);

  return {
    from: new Date(range.from).toISOString(),
    to: new Date(range.to).toISOString(),
    sort,
    totals: totalsOf(inside.map((session) => session.entry)),
    ...spanOf(population),
    sessions: ranked(rows, sort).slice(0, limit),
    top: query.has('top') && top > 0 ? ranked(rows, 'tokens').slice(0, Math.min(500, top)) : null,
  };
}

/** The range snapped outward onto a grid of `size` that is `offset` minutes east of UTC. */
function snapped(range: Range, size: number, offset: number): Range {
  const shift = offset * 60_000;
  const from = Math.floor((range.from + shift) / size) * size - shift;
  const to = Math.ceil((range.to + shift) / size) * size - shift;
  return { from, to };
}

export function historyOf(ctx: RouteContext): WorkLogHistory {
  const { query, state } = ctx;
  const asked = rangeOf(query, state.now);
  const offset = Number(query.get('offsetMinutes'));
  const bucket = asked.to - asked.from <= 2 * DAY ? 'hour' : 'day';
  const size = bucket === 'hour' ? HOUR : DAY;
  const grid = snapped(asked, size, Number.isFinite(offset) ? offset : 0);
  const from = Math.max(grid.from, grid.to - MOST_BUCKETS * size);

  const population = filteredSessions(ctx);
  const inside = population.filter((session) => inRange(session, { from, to: grid.to }));
  const buckets: WorkLogBucket[] = [];
  for (let start = from; start < grid.to; start += size) {
    const here = inside.filter((session) => inRange(session, { from: start, to: start + size }));
    buckets.push({
      start: new Date(start).toISOString(),
      end: new Date(start + size).toISOString(),
      totals: totalsOf(here.map((session) => session.entry)),
    });
  }
  return {
    from: new Date(from).toISOString(),
    to: new Date(grid.to).toISOString(),
    bucket,
    totals: totalsOf(inside.map((session) => session.entry)),
    ...spanOf(population),
    buckets,
  };
}

function medianOf(values: number[]): number | null {
  if (values.length === 0) return null;
  const sorted = [...values].sort((a, b) => a - b);
  const middle = sorted.length >> 1;
  return sorted.length % 2 === 1 ? sorted[middle] : Math.round((sorted[middle - 1] + sorted[middle]) / 2);
}

function present(values: (number | null)[]): number[] {
  return values.flatMap((value) => (value === null ? [] : [value]));
}

function byPlaybookOf(ctx: RouteContext): WorkLogByPlaybook {
  const { query, state } = ctx;
  const range = rangeOf(query, state.now);
  const inside = filteredSessions(ctx).filter((session) => inRange(session, range));
  const nameOf = (id: number | null): string | null => (id === null ? null : (state.statuses.find((status) => status.id === id)?.name ?? null));

  const groups = new Map<string, LoggedSession[]>();
  for (const session of inside) {
    const { entry } = session;
    const key = JSON.stringify([
      entry.playbookKey,
      entry.playbookFromStatusId,
      entry.playbookToStatusId,
      entry.issueType,
      entry.playbookModel,
      entry.playbookEffort,
      entry.outcome,
      entry.reason,
      entry.modelFrom,
    ]);
    groups.set(key, [...(groups.get(key) ?? []), session]);
  }

  const built: [string, WorkLogByPlaybookRow][] = [...groups.entries()].map(([key, sessions]) => {
    const entries = sessions.map((session) => session.entry);
    const totals = totalsOf(entries);
    const first = entries[0];
    const row: WorkLogByPlaybookRow = {
      playbookKey: first.playbookKey,
      fromStatusId: first.playbookFromStatusId,
      fromStatusName: nameOf(first.playbookFromStatusId),
      toStatusId: first.playbookToStatusId,
      toStatusName: nameOf(first.playbookToStatusId),
      issueType: first.issueType,
      model: first.playbookModel,
      effort: first.playbookEffort,
      outcome: first.outcome,
      reason: first.reason,
      modelFrom: first.modelFrom,
      sessions: totals.sessions,
      errors: totals.errors,
      undescribed: entries.filter((entry) => !entry.described).length,
      turns: entries.reduce((sum, entry) => sum + entry.turns, 0),
      inputTokens: totals.inputTokens,
      outputTokens: totals.outputTokens,
      cacheCreationTokens: totals.cacheCreationTokens,
      cacheReadTokens: totals.cacheReadTokens,
      totalTokens: totals.totalTokens,
      costUsd: totals.costUsd,
      unpricedSessions: totals.unpricedSessions,
      medianPeakContextTokens: medianOf(present(entries.map((entry) => entry.peakContextTokens))),
      maxPeakContextTokens: present(entries.map((entry) => entry.peakContextTokens)).reduce<number | null>((most, value) => (most === null ? value : Math.max(most, value)), null),
      medianPromptChars: medianOf(present(entries.map((entry) => entry.promptChars))),
    };
    return [key, row];
  });
  // Heaviest first; equal weights are settled on the grouping itself.
  const rows = built.sort(([ka, a], [kb, b]) => b.totalTokens - a.totalTokens || ka.localeCompare(kb)).map(([, row]) => row);
  return { from: new Date(range.from).toISOString(), to: new Date(range.to).toISOString(), rows };
}

export const routes: Route[] = [
  get('/api/work-log/sessions', (ctx) => json(sessionsOf(ctx))),
  get('/api/work-log/history', (ctx) => json(historyOf(ctx))),
  get('/api/work-log/by-playbook', (ctx) => json(byPlaybookOf(ctx))),
];
