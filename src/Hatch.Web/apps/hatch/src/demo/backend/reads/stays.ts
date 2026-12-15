/* Where each issue stood, and when: its stays in a column, read off its
   `status_changed` events. Every report that draws time - the timeline, the
   cumulative flow, the board health - counts from these, so none of them can
   disagree about when an issue was where. The rules mirror the server's. */

import type { Issue, IssueEvent } from '../../../types';
import type { DemoState } from '../state';
import { columnsOf } from './columns';

/** One stay in one column. `to` is null while the issue is still there. */
export interface Stay {
  statusId: number;
  from: number;
  to: number | null;
}

/** A number off an event's payload, or null where it holds none. */
export function numberOf(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

/** The column moves of `issue`, oldest first. */
export function movesOf(state: DemoState, issue: Issue): IssueEvent[] {
  return (state.events[issue.key] ?? [])
    .filter((event) => event.kind === 'status_changed')
    .sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id - b.id);
}

/** Every stay of `issue`, oldest first: the stays of no length dropped, the
    stays in a column the board no longer has skipped, and neighbours in one
    column made one. */
export function staysOf(state: DemoState, issue: Issue): Stay[] {
  const created = Date.parse(issue.createdAt);
  const moves = movesOf(state, issue);
  const raw: Stay[] = [];

  if (moves.length === 0) {
    raw.push({ statusId: issue.statusId, from: created, to: null });
  } else {
    const first = numberOf(moves[0].payload?.fromId);
    if (first !== null) raw.push({ statusId: first, from: created, to: Date.parse(moves[0].at) });
    moves.forEach((move, index) => {
      const statusId = numberOf(move.payload?.toId);
      if (statusId === null) return;
      const next = moves[index + 1];
      raw.push({ statusId, from: Date.parse(move.at), to: next === undefined ? null : Date.parse(next.at) });
    });
  }

  const known = new Set(state.statuses.map((status) => status.id));
  const stays: Stay[] = [];
  for (const stay of raw) {
    if (stay.to !== null && stay.to <= stay.from) continue;
    if (!known.has(stay.statusId)) continue;
    const last = stays[stays.length - 1];
    if (last !== undefined && last.statusId === stay.statusId && last.to === stay.from) last.to = stay.to;
    else stays.push({ ...stay });
  }
  return stays;
}

/** The stays of every issue, by key. */
export function allStaysOf(state: DemoState): Map<string, Stay[]> {
  return new Map(state.issues.map((issue) => [issue.key, staysOf(state, issue)]));
}

/** The columns an issue is being worked in: not deferred, after the first, not terminal. */
export function activeColumns(state: DemoState): Set<number> {
  const lane = columnsOf(state).filter((status) => !status.isDeferred);
  return new Set(lane.slice(1).filter((status) => !status.isTerminal).map((status) => status.id));
}

/** Whether `stay` holds the instant `at`. */
export function holds(stay: Stay, at: number): boolean {
  return stay.from <= at && (stay.to === null || at < stay.to);
}

/** The number after the dash in an issue key. */
export function numberOfKey(key: string): number {
  return Number(key.slice(key.lastIndexOf('-') + 1)) || 0;
}
