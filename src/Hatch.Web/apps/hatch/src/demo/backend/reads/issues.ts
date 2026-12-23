/* The issue reads: the filtered list, one issue, and what hangs off it. */

import type { Capability, Dream, Issue, ServedCapability, WorkLog, WorkLogTotals } from '../../../types';
import { cardsOf, openQuestionsOf } from '../cards';
import { countOf, holds, isUnder, numbersOf } from '../filters';
import { get, json, notFound, type Route, type RouteContext } from '../router';

/** Answers for the issue the path names, or a 404 that says no such issue. */
function forIssue(answer: (issue: Issue, ctx: RouteContext) => unknown): (ctx: RouteContext) => Response {
  return (ctx) => {
    const key = ctx.params.key;
    const issue = ctx.state.issues.find((candidate) => candidate.key === key);
    return issue === undefined ? notFound(`There is no issue ${key}.`) : json(answer(issue, ctx));
  };
}

/** The page size the issue list answers with when it is not told one, and the most it will. */
const DEFAULT_LIMIT = 500;
const MAX_LIMIT = 2000;

/** The filters `getIssues` and `searchIssues` send, AND-ed. A field that is
    present and empty is a question of its own: `parentKey=` means no parent. */
function filtered(ctx: RouteContext): Issue[] {
  const { query, state } = ctx;
  const projectIds = numbersOf(query, 'projectId');
  const type = query.get('type');
  const statusId = query.get('statusId');
  const parentKey = query.get('parentKey');
  const ancestorKey = query.get('ancestorKey');
  const text = query.get('text');
  const filedFromKey = query.get('filedFromKey');

  return state.issues.filter((issue) => {
    if (projectIds.length > 0 && !projectIds.includes(issue.projectId)) return false;
    if (type !== null && issue.type !== type) return false;
    if (statusId !== null && issue.statusId !== Number(statusId)) return false;
    if (parentKey !== null && (parentKey === '' ? issue.parentKey !== null : issue.parentKey !== parentKey)) return false;
    if (ancestorKey !== null && !isUnder(state, issue, ancestorKey)) return false;
    if (filedFromKey !== null) {
      const from = issue.filedFromKey ?? '';
      if (from !== filedFromKey) return false;
    }
    if (text !== null && text !== '') {
      const words = [issue.key, issue.title, issue.description, issue.specification];
      if (!words.some((word) => holds(word, text))) return false;
    }
    return true;
  });
}

const NO_TOTALS: WorkLogTotals = {
  sessions: 0,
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

function workLogOf(ctx: RouteContext, key: string): WorkLog {
  return ctx.state.workLogs[key] ?? { key, totals: NO_TOTALS, own: NO_TOTALS, entries: [] };
}

function dreamsOf(dreams: Dream[], key: string): Dream[] {
  return dreams.filter((dream) => dream.wovenInto.includes(key));
}

/** The capabilities `key` serves, each as the row the epic's page draws. */
export function servedBy(capabilities: Record<string, Capability[]>, key: string): ServedCapability[] {
  return Object.entries(capabilities).flatMap(([ambitionKey, list]) =>
    list
      .filter((capability) => capability.servedBy.includes(key))
      .map((capability) => ({
        ambitionKey,
        capabilityId: capability.id,
        position: capability.position,
        statement: capability.statement,
        state: capability.state,
        projectKey: ambitionKey.split('-')[0],
      })),
  );
}

export const routes: Route[] = [
  get('/api/issues', (ctx) => {
    const offset = countOf(ctx.query, 'offset', 0);
    const limit = Math.min(MAX_LIMIT, Math.max(1, countOf(ctx.query, 'limit', DEFAULT_LIMIT)));
    // Paged in the order the cards come in, so a page and the whole read agree.
    return json(cardsOf(ctx.state, filtered(ctx)).slice(offset, offset + limit));
  }),
  get('/api/issues/:key', forIssue((issue) => issue)),
  get('/api/issues/:key/questions', forIssue((issue, ctx) =>
    ctx.query.get('open') === 'false'
      ? ctx.state.questions.filter((question) => question.issueKey === issue.key)
      : openQuestionsOf(ctx.state.questions, issue.key),
  )),
  get('/api/issues/:key/comments', forIssue((issue, ctx) => ctx.state.comments[issue.key] ?? [])),
  get('/api/issues/:key/events', forIssue((issue, ctx) => ctx.state.events[issue.key] ?? [])),
  get('/api/issues/:key/dreams', forIssue((issue, ctx) => dreamsOf(ctx.state.dreams, issue.key))),
  get('/api/issues/:key/capabilities', forIssue((issue, ctx) => ctx.state.capabilities[issue.key] ?? [])),
  get('/api/issues/:key/serves', forIssue((issue, ctx) => servedBy(ctx.state.capabilities, issue.key))),
  get('/api/issues/:key/passes', forIssue(() => [])),
  get('/api/issues/:key/changes', forIssue(() => [])),
  get('/api/issues/:key/budget', forIssue(() => ({ budgetUsd: null, spentUsd: 0, unpricedSessions: 0, spent: false }))),
  get('/api/issues/:key/work-log', forIssue((issue, ctx) => workLogOf(ctx, issue.key))),
  get('/api/attachments', () => json([])),
];
