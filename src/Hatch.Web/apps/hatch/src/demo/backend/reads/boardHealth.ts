/* The board's health over a window: twenty-four bars of moves and standing,
   how old the work in flight is against what is normal for its column, and a
   lane for each runner. Every number is counted from the stays and the events
   on each request. */

import type {
  BoardHealth,
  BoardHealthAges,
  BoardHealthBand,
  BoardHealthBar,
  BoardHealthCell,
  BoardHealthIssue,
  BoardHealthLane,
  Issue,
  IssueEvent,
  Runner,
} from '../../../types';
import { runnerActivity } from '../../../lib/runners';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { columnsOf, implementationColumn, isOpen, reviewColumns } from './columns';
import { childIndexOf } from './rollup';
import { activeColumns, allStaysOf, holds, numberOf, type Stay } from './stays';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const BARS = 24;
/** The shortest history a column needs before it has a normal. */
const MOST_STAYS_FOR_NORMAL = 10;
const WINDOWS: Record<string, number> = { '2h': 2, '4h': 4, '8h': 8, '12h': 12, '24h': 24 };
const iso = (at: number): string => new Date(at).toISOString();

interface Move {
  at: number;
  actor: string;
  issue: Issue;
}

/** The forward moves in every issue in scope: into a column that sorts after the one it left. */
function forwardMoves(state: DemoState, scope: Issue[]): Move[] {
  const place = new Map(columnsOf(state).map((status, index) => [status.id, index]));
  const moves: Move[] = [];
  for (const issue of scope) {
    for (const event of state.events[issue.key] ?? []) {
      if (event.kind !== 'status_changed') continue;
      const fromId = numberOf(event.payload?.fromId);
      const toId = numberOf(event.payload?.toId);
      const before = fromId === null ? undefined : place.get(fromId);
      const after = toId === null ? undefined : place.get(toId);
      if (before === undefined || after === undefined || after <= before) continue;
      moves.push({ at: Date.parse(event.at), actor: event.actor, issue });
    }
  }
  return moves;
}

/** The nearest-rank 90th percentile of `values`, or null with too few. */
function normalOf(values: number[]): number | null {
  if (values.length < MOST_STAYS_FOR_NORMAL) return null;
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.ceil(0.9 * sorted.length) - 1];
}

function bandOf(seconds: number, normal: number | null): BoardHealthBand {
  if (normal === null) return 'noNormal';
  if (seconds < normal / 2) return 'healthy';
  return seconds <= normal ? 'aging' : 'pastNormal';
}

/**
 * One issue's own level at `at`: what the newest `priority_changed` at or before it set, else what
 * the first one after it replaced, else the level on the issue today. A level that is not named is
 * `inherit`.
 */
function ownLevelAt(state: DemoState, issue: Issue, at: number): string {
  const trail = (state.events[issue.key] ?? [])
    .filter((event) => event.kind === 'priority_changed')
    .sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id - b.id);
  if (trail.length === 0) return issue.priorityOwn;
  const last = trail.filter((event) => Date.parse(event.at) <= at).pop();
  const level = last === undefined ? trail[0].payload?.from : last.payload?.to;
  return typeof level === 'string' ? level : 'inherit';
}

/** The issue and the ancestors whose level can reach it, nearest first. Projects are not read. */
export function chainOf(state: DemoState, issue: Issue): Issue[] {
  const chain: Issue[] = [];
  let at: Issue | undefined = issue;
  while (at !== undefined && !chain.includes(at)) {
    chain.push(at);
    const parentKey: string | null = at.parentKey;
    at = parentKey === null ? undefined : state.issues.find((candidate) => candidate.key === parentKey);
  }
  return chain;
}

/** Since when `issue`'s own project has been paused, or null where it is not. The sample keeps no earlier pause. */
function projectPausedSince(state: DemoState, issue: Issue): number | null {
  const { id, priority, priorityAt } = state.project;
  if (issue.projectId !== id || priority !== 'paused') return null;
  return priorityAt === null ? -Infinity : Date.parse(priorityAt);
}

/** Whether the first issue of `chain` was paused at `at`: its project was, or the first own level set, walking up. */
function pausedAt(state: DemoState, chain: Issue[], at: number): boolean {
  const since = projectPausedSince(state, chain[0]);
  if (since !== null && since <= at) return true;
  for (const link of chain) {
    const level = ownLevelAt(state, link, at);
    if (level !== 'inherit') return level === 'paused';
  }
  return false;
}

/** When, between `from` and `to`, the issue was paused: oldest first, never two that touch. */
export function pausedStretches(state: DemoState, chain: Issue[], from: number, to: number): { from: number; to: number }[] {
  if (to <= from) return [];
  const inside = chain
    .flatMap((link) => state.events[link.key] ?? [])
    .filter((event) => event.kind === 'priority_changed')
    .map((event) => Date.parse(event.at))
    .filter((at) => at > from && at < to);
  const project = projectPausedSince(state, chain[0]);
  if (project !== null && project > from && project < to) inside.push(project);
  const cuts = [...new Set([from, to, ...inside])].sort((a, b) => a - b);
  const paused: { from: number; to: number }[] = [];
  for (let i = 1; i < cuts.length; i += 1) {
    if (!pausedAt(state, chain, cuts[i - 1])) continue;
    const last = paused.at(-1);
    if (last?.to === cuts[i - 1]) last.to = cuts[i];
    else paused.push({ from: cuts[i - 1], to: cuts[i] });
  }
  return paused;
}

/** How many milliseconds of `from` to `to` the issue was paused, once however many links paused it. */
function pausedBetween(state: DemoState, chain: Issue[], from: number, to: number): number {
  return pausedStretches(state, chain, from, to).reduce((sum, s) => sum + (s.to - s.from), 0);
}

/** Whether `issue` is parked: paused now, and in neither a done nor a deferred column. It waits on nobody. */
export function isParked(state: DemoState, issue: Issue): boolean {
  return isOpen(state, issue) && pausedAt(state, chainOf(state, issue), state.now.getTime());
}

/** How many milliseconds of `from` to `to` `issue` was paused, which a wait leaves out. */
export function pausedFor(state: DemoState, issue: Issue, from: number, to: number): number {
  return pausedBetween(state, chainOf(state, issue), from, to);
}

/** The moment a question was answered, or null while it is open. */
function answeredAt(state: DemoState, key: string, id: number): number | null {
  const question = state.questions.find((candidate) => candidate.id === id && candidate.issueKey === key);
  const times = (question?.answers ?? []).map((answer) => Date.parse(answer.createdAt));
  return times.length === 0 ? null : Math.min(...times);
}

/** When a runner held a claim: from its `claim_taken` to the release that followed. */
function claimSpans(state: DemoState, runner: Runner, now: number): { from: number; to: number }[] {
  const spans: { from: number; to: number }[] = [];
  for (const issue of state.issues) {
    const events: IssueEvent[] = [...(state.events[issue.key] ?? [])].sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id - b.id);
    events.forEach((event, at) => {
      if (event.kind !== 'claim_taken' || event.actor !== runner.name) return;
      const release = events.slice(at + 1).find((later) => later.kind === 'claim_released' && later.actor === runner.name);
      const heldNow = issue.claim?.runner === runner.name;
      const from = Date.parse(event.at);
      spans.push({ from, to: release !== undefined ? Date.parse(release.at) : heldNow ? now : from });
    });
  }
  return spans;
}

function healthOf(state: DemoState, query: URLSearchParams): Response {
  const asked = query.get('window') ?? '8h';
  const hours = WINDOWS[asked];
  if (hours === undefined) return json({ error: `The window ${asked} is not one of 2h, 4h, 8h, 12h or 24h.` }, 400);

  const now = state.now.getTime();
  const keys = query.getAll('project').map((key) => key.toLowerCase());
  const scope = state.issues.filter((issue) => keys.length === 0 || keys.includes(issue.projectKey.toLowerCase()));
  const barMs = (hours * HOUR) / BARS;
  const lastStart = Math.floor(now / barMs) * barMs;
  const first = lastStart - (BARS - 1) * barMs;

  const index = childIndexOf(state);
  const hasChildren = (issue: Issue): boolean => (index.get(issue.key) ?? []).length > 0;
  const stays = allStaysOf(state);
  const active = activeColumns(state);
  const terminal = new Set(state.statuses.filter((status) => status.isTerminal).map((status) => status.id));
  const review = reviewColumns(state)[0];
  const runnerNames = new Set(state.runners.map((runner) => runner.name));
  const personNames = new Set(state.people.map((person) => person.name));

  // What is normal for a column: the stays of childless issues that ended in the last thirty days,
  // less the time each was paused. A stay paused from entry to exit says nothing.
  const normals = new Map<number, number | null>();
  for (const status of state.statuses) {
    const seconds = scope
      .filter((issue) => !hasChildren(issue))
      .flatMap((issue) =>
        (stays.get(issue.key) ?? [])
          .filter((stay) => stay.statusId === status.id && stay.to !== null && stay.to <= now && stay.to > now - 30 * DAY)
          .flatMap((stay) => {
            const to = stay.to ?? 0;
            const paused = pausedBetween(state, chainOf(state, issue), stay.from, to);
            const counted = to - stay.from - paused;
            return paused > 0 && counted <= 0 ? [] : [Math.floor(counted / 1000)];
          }),
      );
    normals.set(status.id, normalOf(seconds));
  }

  const stayAt = (issue: Issue, at: number): Stay | undefined => (stays.get(issue.key) ?? []).find((stay) => holds(stay, at));
  const moves = forwardMoves(state, scope);
  const seconds = (from: number, at: number): number => Math.max(0, Math.floor((at - from) / 1000));
  const longest = (values: number[]): number | null => (values.length === 0 ? null : Math.max(...values));
  /** How long the issue stood in the column to `at`, less the time it was paused there. */
  const countedSeconds = (issue: Issue, stay: Stay, at: number): number =>
    Math.max(0, Math.floor((at - stay.from - pausedBetween(state, chainOf(state, issue), stay.from, at)) / 1000));

  const barAt = (position: number): BoardHealthBar => {
    const start = first + position * barMs;
    const last = position === BARS - 1;
    const end = last ? now : start + barMs;
    const read = end;
    const inside = (at: number): boolean => at >= start && (last ? at <= end : at < end);
    const here = moves.filter((move) => inside(move.at));
    const runner = here.filter((move) => runnerNames.has(move.actor)).length;
    const person = here.filter((move) => !runnerNames.has(move.actor) && personNames.has(move.actor)).length;

    const flying = scope.flatMap((issue) => {
      const stay = stayAt(issue, read);
      return stay !== undefined && active.has(stay.statusId) ? [{ issue, stay }] : [];
    });
    const done = scope.filter((issue) => {
      const stay = stayAt(issue, read);
      return stay !== undefined && terminal.has(stay.statusId);
    }).length;
    // The last bar is what waits now, so it leaves parked issues out.
    const waitsNow = (issue: Issue): boolean => !last || !isParked(state, issue);
    const reviewing = review === undefined ? [] : scope.filter((issue) => stayAt(issue, read)?.statusId === review.id && waitsNow(issue));
    const asking = state.questions.filter((question) => {
      const issue = scope.find((candidate) => candidate.key === question.issueKey);
      if (issue === undefined || !waitsNow(issue) || Date.parse(question.askedAt) > read) return false;
      const answered = answeredAt(state, question.issueKey, question.id);
      return answered === null || answered > read;
    });

    // Only the issues in play are aged: a leaf that was paused at the read is left out, and the time
    // one was paused in its column is left out of its age. The count in flight above keeps it.
    const counted = flying.flatMap(({ issue, stay }) =>
      hasChildren(issue) || pausedAt(state, chainOf(state, issue), read) ? [] : [{ issue, stay, age: countedSeconds(issue, stay, read) }],
    );
    const ages: BoardHealthAges = { healthy: 0, aging: 0, pastNormal: 0, noNormal: 0 };
    for (const { stay, age } of counted) ages[bandOf(age, normals.get(stay.statusId) ?? null)] += 1;
    /** How long `issue` has waited since `from`; the last bar leaves the time it was paused out. */
    const waited = (issue: Issue, from: number): number => seconds(from + (last ? pausedFor(state, issue, from, read) : 0), read);
    const waits = [
      ...reviewing.map((issue) => waited(issue, stayAt(issue, read)?.from ?? read)),
      ...asking.map((question) => waited(scope.find((candidate) => candidate.key === question.issueKey)!, Date.parse(question.askedAt))),
    ];
    return {
      start: iso(start),
      end: iso(end),
      board: here.length - runner - person,
      runner,
      person,
      moved: here.length,
      waiting: reviewing.length + asking.length,
      inFlight: flying.length,
      done,
      waitingPullRequests: reviewing.length,
      waitingQuestions: asking.length,
      oldestInFlightSeconds: longest(counted.map(({ age }) => age)),
      oldestWaitSeconds: longest(waits),
      ages,
    };
  };

  const bars = scope.length === 0 ? [] : Array.from({ length: BARS }, (_, position) => barAt(position));
  const windowStart = first;
  const total = bars.reduce((sum, bar) => sum + bar.moved, 0);
  const previousTotal = moves.filter((move) => move.at >= windowStart - hours * HOUR && move.at < windowStart).length;

  const flyingNow: BoardHealthIssue[] = scope
    .flatMap((issue) => {
      const stay = stayAt(issue, now);
      if (stay === undefined || !active.has(stay.statusId) || hasChildren(issue) || pausedAt(state, chainOf(state, issue), now)) return [];
      const normal = normals.get(stay.statusId) ?? null;
      const age = countedSeconds(issue, stay, now);
      return [
        {
          key: issue.key,
          title: issue.title,
          statusId: stay.statusId,
          statusName: state.statuses.find((status) => status.id === stay.statusId)?.name ?? '',
          enteredAt: iso(stay.from),
          seconds: age,
          normalSeconds: normal,
          band: bandOf(age, normal),
        },
      ];
    })
    .sort((a, b) => b.seconds - a.seconds || a.key.localeCompare(b.key, undefined, { numeric: true }));

  const lastBar = bars[bars.length - 1];
  const reviewEnds = scope
    .flatMap((issue) => stays.get(issue.key) ?? [])
    .filter((stay) => review !== undefined && stay.statusId === review.id && stay.to !== null)
    .map((stay) => stay.to ?? 0);
  const waitingNow = lastBar !== undefined && lastBar.waiting > 0;

  const lanes: BoardHealthLane[] = state.runners
    .map((runner) => {
      const spans = claimSpans(state, runner, now);
      const cells: BoardHealthCell[] = Array.from({ length: BARS }, (_, position) => {
        const start = first + position * barMs;
        const end = position === BARS - 1 ? now : start + barMs;
        const working = spans.some((span) => span.from < end && span.to > start);
        return { state: working ? 'working' : 'idle', why: null, until: null };
      });
      return {
        name: runner.name,
        up: runnerActivity(runner, state.now) !== 'gone',
        paused: runner.state === 'paused',
        lastSeenAt: runner.lastSeenAt ?? runner.firstSeenAt,
        cells,
      };
    })
    .sort((a, b) => Number(b.up) - Number(a.up) || Date.parse(b.lastSeenAt) - Date.parse(a.lastSeenAt) || a.name.localeCompare(b.name));

  const health: BoardHealth = {
    from: iso(first),
    to: iso(now),
    barMinutes: barMs / MINUTE,
    bars,
    total,
    previousTotal,
    pastNormal: flyingNow.filter((issue) => issue.band === 'pastNormal').length,
    hasWorkColumn: implementationColumn(state) !== null,
    runners: {
      up: lanes.filter((lane) => lane.up).length,
      paused: lanes.filter((lane) => lane.paused).length,
      withLane: lanes.length,
      lanes,
    },
    inFlightIssues: flyingNow,
    lastWaitedAt: waitingNow || reviewEnds.length === 0 ? null : iso(Math.max(...reviewEnds)),
    lastWaitedIsFloor: false,
  };
  return json(health);
}

export const routes: Route[] = [get('/api/board/health', ({ state, query }) => healthOf(state, query))];
