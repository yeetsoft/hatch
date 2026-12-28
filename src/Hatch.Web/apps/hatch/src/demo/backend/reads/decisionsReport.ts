/* What waited on a person over a window, and who answered. Counted from the
   sample's own questions, comments and column moves: a question waits from when
   it was asked to its first answer, and a pull request waits while its issue
   stands in the review column. A question counts as settled by when it was
   settled, and as overturned where it carries the mark. The demo keeps no
   pre-approvals, so none is left out of the count - which is not the server's
   answer, only the one the sample can honestly give. The limit is the project's
   setting, which the sample has none of unless a project carries one, and then
   it is null. */

import type {
  DecisionActor,
  DecisionsOwed,
  DecisionsOwedRow,
  DecisionsOwedStep,
  DecisionsOwedWindow,
  Issue,
  Project,
  Question,
} from '../../../types';
import { numbersOf } from '../filters';
import { get, json, type Route } from '../router';
import type { DemoState } from '../state';
import { reviewColumns } from './columns';
import { movesOf, numberOf, staysOf } from './stays';

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;
const iso = (at: number): string => new Date(at).toISOString();

interface Window {
  from: number;
  to: number;
}

/** A person or key's first answer to `question`, or null where it has none. */
function firstAnswer(question: Question) {
  const answers = [...question.answers].sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt));

  return answers[0] ?? null;
}

/** Whole seconds at the `p` quantile of `sorted`, nearest rank; null for none. */
function quantile(sorted: number[], p: number): number | null {
  if (sorted.length === 0) return null;

  return sorted[Math.min(sorted.length - 1, Math.ceil(p * sorted.length) - 1)];
}

/** The people and keys behind `names`, most first, then by name. */
function actorsOf(names: { name: string; kind: DecisionActor['kind'] }[]): DecisionActor[] {
  const counts = new Map<string, DecisionActor>();

  for (const { name, kind } of names) {
    const id = `${kind}:${name}`;
    const held = counts.get(id);
    if (held) held.count += 1;
    else counts.set(id, { name, kind, count: 1 });
  }

  return [...counts.values()].sort((a, b) => b.count - a.count || a.name.localeCompare(b.name));
}

/** When `issue` was moved out of review into a protected column, and by whom. */
function approvals(state: DemoState, issue: Issue): { at: number; by: string }[] {
  const review = new Set(reviewColumns(state).map((status) => status.id));
  const protectedIds = new Set(state.statuses.filter((status) => status.isProtected).map((status) => status.id));

  return movesOf(state, issue)
    .filter((move) => {
      const from = numberOf(move.payload?.fromId);
      const to = numberOf(move.payload?.toId);

      return from !== null && to !== null && review.has(from) && protectedIds.has(to);
    })
    .map((move) => ({ at: Date.parse(move.at), by: move.actor }));
}

function stepsOf(state: DemoState, issues: Issue[], questions: Question[], window: Window): DecisionsOwedStep[] {
  const length = window.to - window.from;
  const width = length > 48 * HOUR ? DAY : HOUR;
  const review = new Set(reviewColumns(state).map((status) => status.id));
  const steps: DecisionsOwedStep[] = [];

  for (let start = window.from; start < window.to; start += width) {
    const end = Math.min(start + width, window.to);

    const open = questions
      .map((question) => ({ since: Date.parse(question.askedAt), answered: firstAnswer(question) }))
      .filter(({ since, answered }) => since <= end && (answered === null || Date.parse(answered.createdAt) > end))
      .map(({ since }) => since);

    const inReview = issues
      .filter((issue) => issue.pullRequestUrl !== null && issue.pullRequestUrl !== undefined)
      .flatMap((issue) =>
        staysOf(state, issue)
          .filter((stay) => review.has(stay.statusId) && stay.from <= end && (stay.to === null || stay.to > end))
          .map((stay) => stay.from),
      );

    const oldest = [...open, ...inReview].reduce<number | null>((best, since) => (best === null || since < best ? since : best), null);

    steps.push({
      start: iso(start),
      end: iso(end),
      questions: open.length,
      pullRequests: inReview.length,
      oldestWaitSeconds: oldest === null ? null : Math.max(0, Math.round((end - oldest) / 1000)),
    });
  }

  return steps;
}

function windowOf(state: DemoState, issues: Issue[], questions: Question[], window: Window): DecisionsOwedWindow {
  const within = (at: number) => at >= window.from && at < window.to;

  const asked = questions.filter((question) => within(Date.parse(question.askedAt)));
  const answered = questions
    .map((question) => ({ question, answer: firstAnswer(question) }))
    .filter(({ answer }) => answer !== null && within(Date.parse(answer.createdAt)));

  const waits = answered
    .map(({ question, answer }) => Math.round((Date.parse(answer!.createdAt) - Date.parse(question.askedAt)) / 1000))
    .sort((a, b) => a - b);

  const settled = questions.filter((question) => question.settledAt != null && within(Date.parse(question.settledAt)));

  const approved = issues.flatMap((issue) => approvals(state, issue)).filter(({ at }) => within(at));

  return {
    asked: asked.length,
    answered: answered.length,
    lapsed: 0,
    settled: settled.length,
    overturned: settled.filter((question) => question.overturnedAt != null).length,
    medianWaitSeconds: quantile(waits, 0.5),
    p90WaitSeconds: quantile(waits, 0.9),
    answeredBy: actorsOf(
      answered.map(({ answer }) => ({
        name: answer!.author,
        kind: answer!.authorKind ?? (answer!.author === 'Hatch' ? 'board' : 'unknown'),
      })),
    ),
    approved: approved.length,
    approvedBy: actorsOf(approved.map(({ by }) => ({ name: by, kind: by === 'Hatch' ? 'board' : 'person' }))),
  };
}

function decisionsOf(state: DemoState, query: URLSearchParams): DecisionsOwed {
  const to = Date.parse(query.get('to') ?? '');
  const end = Number.isNaN(to) ? state.now.getTime() : to;
  const from = Date.parse(query.get('from') ?? '');
  const start = Number.isNaN(from) ? end - 7 * DAY : from;
  const window: Window = { from: start, to: Math.max(end, start + 1) };

  const asked = numbersOf(query, 'projectId');
  const scoped = [state.project].filter((project) => asked.length === 0 || asked.includes(project.id));
  const ordered = [...scoped].sort((a, b) => a.key.localeCompare(b.key));

  const rowOf = (projects: Project[], project: Project | null): DecisionsOwedRow => {
    const ids = new Set(projects.map((p) => p.id));
    const issues = state.issues.filter((issue) => ids.has(issue.projectId));
    const keys = new Set(issues.map((issue) => issue.key));
    const questions = state.questions.filter((question) => keys.has(question.issueKey));

    return {
      projectId: project?.id ?? null,
      key: project?.key ?? null,
      limit: project?.decisionsLimit ?? null,
      steps: stepsOf(state, issues, questions, window),
      window: windowOf(state, issues, questions, window),
    };
  };

  return {
    from: iso(window.from),
    to: iso(window.to),
    stepMinutes: window.to - window.from > 48 * HOUR ? 1440 : 60,
    projects: ordered.map((project) => rowOf([project], project)),
    board: rowOf(ordered, null),
  };
}

export const routes: Route[] = [get('/api/reports/decisions', ({ state, query }) => json(decisionsOf(state, query)))];
