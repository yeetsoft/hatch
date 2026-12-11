/* The ambitions reads: each ambition's row, its progress, the report over
   them all, and what has changed since a moment. Every one is worked out from
   the issues, capabilities and questions as they stand. */

import type { AmbitionChangeLine, AmbitionChanges, Issue } from '../../../types';
import { numbersOf } from '../filters';
import { get, json, type Route, type RouteContext } from '../router';
import { factsOf, rowOf } from './ambitionFacts';
import { periodOf, progressOf, reportOf } from './ambitionProgress';
import { byKey, childIndexOf } from './rollup';

const WEEK = 7 * 86_400_000;

/** The ambitions the query asks for: of a type `ambition`, in the projects and of the key it names. */
function ambitionsOf({ state, query }: RouteContext): Issue[] {
  const projectIds = numbersOf(query, 'projectId');
  const keys = query.getAll('key');
  return state.issues
    .filter((issue) => issue.type === 'ambition')
    .filter((issue) => projectIds.length === 0 || projectIds.includes(issue.projectId))
    .filter((issue) => keys.length === 0 || keys.includes(issue.key))
    .sort(byKey);
}

function offsetOf(query: URLSearchParams): number {
  const offset = Number(query.get('offsetMinutes'));
  return Number.isFinite(offset) ? offset : 0;
}

/** The ambition above `issue`, at any depth, or null. */
function ambitionAbove(byKeyMap: Map<string, Issue>, issue: Issue): Issue | null {
  const seen = new Set<string>();
  let at = issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey);
  while (at !== undefined && !seen.has(at.key)) {
    if (at.type === 'ambition') return at;
    seen.add(at.key);
    at = at.parentKey === null ? undefined : byKeyMap.get(at.parentKey);
  }
  return null;
}

function changesOf(ctx: RouteContext): AmbitionChanges {
  const { state, query } = ctx;
  const given = Date.parse(query.get('since') ?? '');
  const since = Number.isNaN(given) ? state.now.getTime() - WEEK : given;
  const ambitions = ambitionsOf({ ...ctx, query: new URLSearchParams([...query].filter(([name]) => name !== 'key')) });
  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));
  const lines: AmbitionChangeLine[] = [];

  for (const ambition of ambitions) {
    for (const capability of state.capabilities[ambition.key] ?? []) {
      const verdict = capability.newestVerdict;
      if (verdict === null || verdict.verdict !== 'holds' || Date.parse(verdict.at) < since) continue;
      lines.push({
        kind: 'holds',
        at: verdict.at,
        ambitionKey: ambition.key,
        ambitionTitle: ambition.title,
        issueKey: ambition.key,
        issueTitle: ambition.title,
        statement: capability.statement,
        lookedAt: verdict.lookedAt,
        serves: null,
        wentAheadOn: null,
        question: null,
        count: null,
      });
    }
  }

  // A question's ambition is the one above its issue; the sample sets the same
  // field, but a question asked since is read the same way.
  const wanted = new Set(ambitions.map((ambition) => ambition.key));
  const asked = new Map<string, typeof state.questions>();
  for (const question of state.questions) {
    if (question.answers.length > 0 || question.level !== 'hold') continue;
    const issue = byKeyMap.get(question.issueKey);
    const ambition = issue === undefined ? null : ambitionAbove(byKeyMap, issue);
    if (ambition === null || !wanted.has(ambition.key)) continue;
    asked.set(question.issueKey, [...(asked.get(question.issueKey) ?? []), question]);
  }
  for (const [issueKey, questions] of asked) {
    const issue = byKeyMap.get(issueKey);
    const ambition = issue === undefined ? null : ambitionAbove(byKeyMap, issue);
    const newest = [...questions].sort((a, b) => Date.parse(b.askedAt) - Date.parse(a.askedAt) || b.id - a.id)[0];
    if (issue === undefined || ambition === null || Date.parse(newest.askedAt) < since) continue;
    lines.push({
      kind: 'asked',
      at: newest.askedAt,
      ambitionKey: ambition.key,
      ambitionTitle: ambition.title,
      issueKey,
      issueTitle: issue.title,
      statement: null,
      lookedAt: null,
      serves: null,
      wentAheadOn: null,
      question: newest.body.split('\n')[0],
      count: questions.length,
    });
  }

  lines.sort((a, b) => Date.parse(b.at) - Date.parse(a.at));
  return { since: new Date(since).toISOString(), basis: Number.isNaN(given) ? 'week' : 'given', omitted: 0, lines };
}

export const routes: Route[] = [
  get('/api/ambitions', (ctx) => {
    const index = childIndexOf(ctx.state);
    return json(ambitionsOf(ctx).map((ambition) => rowOf(ctx.state, factsOf(ctx.state, ambition, index), index)));
  }),
  get('/api/ambitions/progress', (ctx) => {
    const { from, to } = periodOf(ctx.query, ctx.state.now);
    const index = childIndexOf(ctx.state);
    return json(ambitionsOf(ctx).map((ambition) => progressOf(ctx.state, factsOf(ctx.state, ambition, index), from, to, offsetOf(ctx.query))));
  }),
  get('/api/ambitions/report', (ctx) => {
    const { to } = periodOf(ctx.query, ctx.state.now);
    const asked = ctx.query.get('from');
    const from = asked === 'start' ? 'start' : periodOf(ctx.query, ctx.state.now).from;
    return json(reportOf(ctx.state, ambitionsOf(ctx), from, to, offsetOf(ctx.query)));
  }),
  get('/api/ambitions/changes', (ctx) => json(changesOf(ctx))),
];
