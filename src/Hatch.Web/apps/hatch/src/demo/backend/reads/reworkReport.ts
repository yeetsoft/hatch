/* How much work came back, per project, over a window and the window before it
   of the same length. Tickets done, the sessions on them and the sessions that
   errored having spent nothing are counted from the sample's own events and
   work logs. The demo keeps no merge checks and no fix-up starts, so a project
   that merges through pull requests reports those as none - which is not the
   server's answer, only the one the sample can honestly give. */

import type { Issue, Project, Rework, ReworkPeriod, ReworkPullRequests, ReworkRow } from '../../../types';
import { numbersOf } from '../filters';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { columnsOf } from './columns';
import { childIndexOf } from './rollup';
import { movesOf, numberOf } from './stays';
import { allSessions } from './workLogRange';

const DAY = 86_400_000;
const iso = (at: number): string => new Date(at).toISOString();

interface Window {
  from: number;
  to: number;
}

/** The mean of `total` over `count`, or null where there is nothing to divide by. */
const per = (total: number, count: number): number | null => (count === 0 ? null : total / count);

/** When `issue` first moved into a terminal column, or null if it never has. */
function firstDoneAt(state: DemoState, issue: Issue): number | null {
  const terminal = new Set(columnsOf(state).filter((status) => status.isTerminal).map((status) => status.id));

  for (const move of movesOf(state, issue)) {
    const to = numberOf(move.payload?.toId);
    if (to !== null && terminal.has(to)) return Date.parse(move.at);
  }

  return null;
}

function periodOf(state: DemoState, projects: Project[], window: Window): ReworkPeriod {
  const ids = new Set(projects.map((project) => project.id));
  const parents = new Set(childIndexOf(state).keys());
  const mine = state.issues.filter((issue) => ids.has(issue.projectId));

  const done = mine.filter((issue) => {
    if (parents.has(issue.key)) return false;
    const at = firstDoneAt(state, issue);
    return at !== null && at >= window.from && at < window.to;
  });
  const doneKeys = new Set(done.map((issue) => issue.key));

  const sessions = allSessions(state).filter(({ issue }) => ids.has(issue.projectId));
  const sessionsOnDone = sessions.filter(({ issue }) => doneKeys.has(issue.key)).length;

  const errored = new Map<string, number>();
  for (const { entry, issue } of sessions) {
    const at = Date.parse(entry.endedAt);
    if (!entry.isError || entry.totalTokens > 0 || at < window.from || at >= window.to) continue;
    errored.set(issue.key, (errored.get(issue.key) ?? 0) + 1);
  }
  const top = [...errored.entries()]
    .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
    .slice(0, 3)
    .map(([key, count]) => ({ key, count }));

  const viaPullRequests = projects.filter((project) => project.landing === 'pull-request').map((project) => project.id);
  const merged = done.filter((issue) => viaPullRequests.includes(issue.projectId) && issue.pullRequestUrl !== null).length;
  const pullRequests: ReworkPullRequests | null =
    viaPullRequests.length === 0
      ? null
      : {
          merged,
          fixUpSessions: 0,
          fixUpCostUsd: 0,
          fixUpUnpriced: 0,
          builds: 0,
          conflicts: 0,
          fixUpSessionsPerPullRequest: per(0, merged),
          fixUpCostUsdPerPullRequest: per(0, merged),
          buildsPerPullRequest: per(0, merged),
          conflictsPerPullRequest: per(0, merged),
        };

  return {
    ticketsDone: done.length,
    sessionsOnDone,
    sessionsPerTicketDone: per(sessionsOnDone, done.length),
    erroredNoSpend: [...errored.values()].reduce((sum, n) => sum + n, 0),
    erroredNoSpendTop: top,
    pullRequests,
  };
}

function reworkOf(state: DemoState, query: URLSearchParams): Rework {
  const to = Date.parse(query.get('to') ?? '');
  const end = Number.isNaN(to) ? state.now.getTime() : to;
  const from = Date.parse(query.get('from') ?? '');
  const start = Number.isNaN(from) ? end - 7 * DAY : from;
  const length = Math.max(end - start, 1);

  const current: Window = { from: start, to: end };
  const previous: Window = { from: start - length, to: start };

  const asked = numbersOf(query, 'projectId');
  const scoped = [state.project].filter((project) => asked.length === 0 || asked.includes(project.id));
  const ordered = [...scoped].sort((a, b) => a.key.localeCompare(b.key));

  const rowOf = (projects: Project[], project: Project | null): ReworkRow => ({
    projectId: project?.id ?? null,
    key: project?.key ?? null,
    current: periodOf(state, projects, current),
    previous: periodOf(state, projects, previous),
  });

  return {
    from: iso(current.from),
    to: iso(current.to),
    previousFrom: iso(previous.from),
    previousTo: iso(previous.to),
    projects: ordered.map((project) => rowOf([project], project)),
    board: rowOf(ordered, null),
  };
}

export const routes: Route[] = [get('/api/reports/rework', ({ state, query }) => json(reworkOf(state, query)))];
