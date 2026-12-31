/* How the time of finished tickets split, per project and for the board. A
   ticket's span runs from its first stay in a column of the WIP section to its
   first move into a terminal column, and it counts when that move falls in the
   window. Inside the span, the time an agent had a session on the ticket is
   `agent`; the rest is `person` where the ticket is marked for human work and
   `runner` otherwise. Time parked - paused, by its own level or one above it,
   outside a deferred column - goes to none of them, and a ticket parked the
   whole span is left out; a project pause counts from when it was set, the only
   one the sample keeps. The demo keeps no claims, no builds, no dependencies and
   no merge train, so the other four reasons are always none - which is not the
   server's answer, only the one the sample can honestly give. */

import type { Issue, Project, TimeSplit, TimeSplitReason, TimeSplitRow, TimeSplitTicket, WaitWeeks } from '../../../types';
import { REASONS, type Reason } from '../../../lib/timeSplit';
import { numbersOf } from '../filters';
import { wipSection } from '../../sample/project';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { categoryAsked, inCategory } from './categoryFilter';
import { chainOf, pausedStretches } from './boardHealth';
import { columnsOf } from './columns';
import { childIndexOf } from './rollup';
import { movesOf, numberOf, staysOf } from './stays';
import { allSessions } from './workLogRange';

const DAY = 86_400_000;
const iso = (at: number): string => new Date(at).toISOString();
const round2 = (n: number): number => Math.round(n * 100) / 100;

/** A finished ticket with the span it took and how the seconds divided. */
interface Finished {
  ticket: TimeSplitTicket;
  projectId: number;
  end: number;
}

/** When `issue` first moved into a terminal column, or null if it never has. */
function firstDoneAt(state: DemoState, issue: Issue): number | null {
  const terminal = new Set(columnsOf(state).filter((status) => status.isTerminal).map((status) => status.id));

  for (const move of movesOf(state, issue)) {
    const to = numberOf(move.payload?.toId);
    if (to !== null && terminal.has(to)) return Date.parse(move.at);
  }

  return null;
}

/** When `issue` first stood in a column of the WIP section, or null if it never did. */
function firstSectionAt(state: DemoState, issue: Issue): number | null {
  const section = new Set(wipSection.statusIds);

  return staysOf(state, issue).find((stay) => section.has(stay.statusId))?.from ?? null;
}

/** The pieces of `[start, end]` in which `issue` was not parked. A paused ticket
    in a deferred column is not parked: it still waits on a person. */
function movingIn(state: DemoState, issue: Issue, start: number, end: number): { from: number; to: number }[] {
  const deferred = new Set(columnsOf(state).filter((status) => status.isDeferred).map((status) => status.id));
  const shelved = staysOf(state, issue).filter((stay) => deferred.has(stay.statusId));

  let parked = pausedStretches(state, chainOf(state, issue), start, end);
  for (const stay of shelved) {
    const until = stay.to ?? end;
    parked = parked.flatMap((p) =>
      [
        { from: p.from, to: Math.min(p.to, stay.from) },
        { from: Math.max(p.from, until), to: p.to },
      ].filter((piece) => piece.to > piece.from),
    );
  }

  const moving: { from: number; to: number }[] = [];
  let at = start;
  for (const p of parked) {
    if (p.from > at) moving.push({ from: at, to: p.from });
    at = p.to;
  }
  if (end > at) moving.push({ from: at, to: end });

  return moving;
}

/** The milliseconds of `[start, end]` that `issue` had a session running. */
function sessionMs(state: DemoState, issue: Issue, start: number, end: number): number {
  let total = 0;
  for (const { entry, issue: owner } of allSessions(state)) {
    if (owner.key !== issue.key) continue;
    const from = Math.max(start, Date.parse(entry.startedAt));
    const to = Math.min(end, Date.parse(entry.startedAt) + entry.durationMs);
    if (to > from) total += to - from;
  }

  return total;
}

function finishedIn(state: DemoState, issue: Issue, from: number, to: number): Finished | null {
  const end = firstDoneAt(state, issue);
  const start = firstSectionAt(state, issue);
  if (end === null || start === null || end < from || end >= to) return null;

  const moving = movingIn(state, issue, start, end);
  const span = Math.round(moving.reduce((sum, piece) => sum + (piece.to - piece.from), 0) / 1000);
  if (span <= 0) return null;

  const worked = moving.reduce((sum, piece) => sum + sessionMs(state, issue, piece.from, piece.to), 0);
  const agent = Math.min(span, Math.round(worked / 1000));
  const seconds: Record<Reason, number> = { agent, person: 0, dependency: 0, wip: 0, build: 0, train: 0, runner: 0 };
  seconds[issue.humanWork === 'human' ? 'person' : 'runner'] = span - agent;

  return {
    projectId: issue.projectId,
    end,
    ticket: { key: issue.key, title: issue.title, spanStart: iso(start), spanEnd: iso(end), seconds },
  };
}

/** The median of `values`, or null where there are none. */
function median(values: number[]): number | null {
  if (values.length === 0) return null;
  const sorted = [...values].sort((a, b) => a - b);
  const mid = Math.floor(sorted.length / 2);

  return sorted.length % 2 === 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
}

function rowOf(finished: Finished[], project: Project | null): TimeSplitRow {
  const tickets = finished.map(({ ticket }) => ticket);
  const total = tickets.reduce((sum, ticket) => sum + REASONS.reduce((s, reason) => s + ticket.seconds[reason], 0), 0);

  const reasons = REASONS.map((reason): TimeSplitReason => {
    const each = tickets.map((ticket) => ticket.seconds[reason]);
    const seconds = each.reduce((sum, n) => sum + n, 0);
    const mid = median(each);

    return {
      reason,
      totalHours: round2(seconds / 3600),
      share: total === 0 ? 0 : round2(seconds / total),
      medianHours: mid === null ? null : round2(mid / 3600),
    };
  });

  return { projectId: project?.id ?? null, key: project?.key ?? null, tickets: tickets.length, reasons };
}

function timeSplitOf(state: DemoState, query: URLSearchParams): TimeSplit {
  const to = Date.parse(query.get('to') ?? '');
  const end = Number.isNaN(to) ? state.now.getTime() : to;
  const from = Date.parse(query.get('from') ?? '');
  const start = Number.isNaN(from) ? end - 7 * DAY : from;

  const asked = numbersOf(query, 'projectId');
  const type = query.get('type');
  const category = categoryAsked(query);
  const ordered = [state.project]
    .filter((project) => asked.length === 0 || asked.includes(project.id))
    .sort((a, b) => a.key.localeCompare(b.key));

  const parents = new Set(childIndexOf(state).keys());
  const finished = state.issues
    .filter((issue) => !parents.has(issue.key) && (type === null || type === '' || issue.type === type) && inCategory(issue, category))
    .flatMap((issue) => {
      const found = finishedIn(state, issue, start, end);
      return found === null ? [] : [found];
    })
    .filter(({ projectId }) => ordered.some((project) => project.id === projectId))
    .sort((a, b) => a.end - b.end || a.ticket.key.localeCompare(b.ticket.key));

  return {
    from: iso(start),
    to: iso(end),
    projects: ordered.map((project) => rowOf(finished.filter(({ projectId }) => projectId === project.id), project)),
    board: rowOf(finished, null),
    tickets: finished.map(({ ticket }) => ticket),
  };
}

const WEEKS = 12;

/** The Monday 00:00 UTC that the week holding `at` began on. */
function mondayOf(at: number): number {
  const day = new Date(at);
  day.setUTCHours(0, 0, 0, 0);
  return day.getTime() - ((day.getUTCDay() + 6) % 7) * DAY;
}

/** The last twelve weeks, each as the split above reads it. The demo's part has made no pass, so none is marked. */
function weeksOf(state: DemoState, query: URLSearchParams): WaitWeeks {
  const now = state.now.getTime();
  const thisMonday = mondayOf(now);

  const weeks = Array.from({ length: WEEKS }, (_, i) => {
    const from = thisMonday - (WEEKS - 1 - i) * 7 * DAY;
    const to = from + 7 * DAY;
    const window = new URLSearchParams(query);
    window.set('from', iso(from));
    window.set('to', iso(Math.min(to, now)));

    const { tickets } = timeSplitOf(state, window);
    const person = tickets.reduce((sum, t) => sum + t.seconds.person, 0);
    const span = tickets.reduce((sum, t) => sum + REASONS.reduce((s, reason) => s + t.seconds[reason], 0), 0);

    return {
      from: iso(from),
      to: iso(to),
      finished: to <= now,
      personHours: round2(person / 3600),
      tickets: tickets.length,
      waited: tickets.filter((t) => t.seconds.person > 0).length,
      share: span === 0 ? 0 : person / span,
      firstPass: false,
    };
  });

  return { weeks };
}

export const routes: Route[] = [
  get('/api/reports/time-split', ({ state, query }) => json(timeSplitOf(state, query))),
  get('/api/reports/time-split/weeks', ({ state, query }) => json(weeksOf(state, query))),
];
