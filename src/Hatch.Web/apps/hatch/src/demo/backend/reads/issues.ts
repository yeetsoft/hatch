/* The issue reads: the filtered list, one issue, and what hangs off it. */

import type { Capability, Dream, Issue, IssueEvent, ServedCapability, WorkLog, WorkLogTotals } from '../../../types';
import { cardsOf, openQuestionsOf, parkedOf, splitLineageOf } from '../cards';
import { countOf, holds, isUnder, numbersOf } from '../filters';
import { humanWorkStateOf } from '../humanWorkState';
import { stuckOf } from './split';
import { badRequest, get, json, notFound, type Route, type RouteContext } from '../router';

/** The server's own defaults and limits - `IssueThreadController`'s. */
const DEFAULT_EVENTS = 100;
const MAX_EVENTS = 500;
const EDIT_TEXT_CUT = 280;

/** `event`, with a long `from`/`to` of a `redescribed` or `respecified` row cut to `EDIT_TEXT_CUT`
    characters and `cut: true` added - or `event` itself where there is nothing to cut. */
function cutEditText(event: IssueEvent): IssueEvent {
  if (event.kind !== 'redescribed' && event.kind !== 'respecified' || event.payload === null) return event;

  const payload = { ...event.payload };
  let cut = false;
  for (const key of ['from', 'to'] as const) {
    const value = payload[key];
    if (typeof value === 'string' && value.length > EDIT_TEXT_CUT) {
      payload[key] = value.slice(0, EDIT_TEXT_CUT);
      cut = true;
    }
  }
  return cut ? { ...event, payload: { ...payload, cut: true } } : event;
}

/**
 * One page of `events`, newest first - `IssueThreadController.GetEvents`'s own rules, over
 * the sample rather than a database: sorted by `at` descending then `id` descending (the
 * sample may not arrive sorted), narrowed by `before` and `kind`, paged by `limit`, and -
 * unless `text=full` - a long edit's texts cut. An error reads as the server's own `BadRequest`
 * sentence, for the route to answer as a 400.
 */
export function eventsPage(events: IssueEvent[], query: URLSearchParams): IssueEvent[] | { error: string } {
  const text = query.get('text');
  if (text !== null && text !== 'full') return { error: `text is "full" or left out - not "${text}"` };

  const rawLimit = query.get('limit');
  const limit = rawLimit === null ? DEFAULT_EVENTS : Number(rawLimit);
  if (!Number.isInteger(limit) || limit < 1 || limit > MAX_EVENTS) return { error: `a limit is between 1 and ${MAX_EVENTS} - not ${rawLimit}` };

  const sorted = [...events].sort((a, b) => Date.parse(b.at) - Date.parse(a.at) || b.id - a.id);

  let narrowed = sorted;
  const before = query.get('before');
  if (before !== null) {
    const beforeId = Number(before);
    const at = sorted.findIndex((event) => event.id === beforeId);
    if (at === -1) return { error: `before names one of this issue's events - ${before} is not one` };
    narrowed = sorted.slice(at + 1);
  }

  const kinds = query.getAll('kind').filter((kind) => kind !== '');
  if (kinds.length > 0) narrowed = narrowed.filter((event) => kinds.includes(event.kind));

  const page = narrowed.slice(0, limit);
  return text === 'full' ? page : page.map(cutEditText);
}

/** One issue as `GET /api/issues/:key` answers it, for the writes that answer with the whole issue too. */
export function issueBody(issue: Issue, ctx: RouteContext) {
  return {
    ...issue,
    parked: parkedOf(ctx.state, issue),
    humanWorkState: humanWorkStateOf(ctx.state, issue),
    splitLineage: splitLineageOf(ctx.state, issue),
    stuck: stuckOf(ctx.state, issue),
  };
}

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
  get('/api/issues/:key', forIssue(issueBody)),
  get('/api/issues/:key/questions', forIssue((issue, ctx) =>
    ctx.query.get('open') === 'false'
      ? ctx.state.questions.filter((question) => question.issueKey === issue.key)
      : openQuestionsOf(ctx.state.questions, issue.key),
  )),
  get('/api/issues/:key/comments', forIssue((issue, ctx) => ctx.state.comments[issue.key] ?? [])),
  get('/api/issues/:key/events', (ctx) => {
    const issue = ctx.state.issues.find((candidate) => candidate.key === ctx.params.key);
    if (issue === undefined) return notFound(`There is no issue ${ctx.params.key}.`);
    const page = eventsPage(ctx.state.events[issue.key] ?? [], ctx.query);
    return 'error' in page ? badRequest(page.error) : json(page);
  }),
  get('/api/issues/:key/dreams', forIssue((issue, ctx) => dreamsOf(ctx.state.dreams, issue.key))),
  get('/api/issues/:key/capabilities', forIssue((issue, ctx) => ctx.state.capabilities[issue.key] ?? [])),
  get('/api/issues/:key/serves', forIssue((issue, ctx) => servedBy(ctx.state.capabilities, issue.key))),
  get('/api/issues/:key/passes', forIssue(() => [])),
  get('/api/issues/:key/changes', forIssue(() => [])),
  get('/api/issues/:key/budget', forIssue(() => ({ budgetUsd: null, spentUsd: 0, unpricedSessions: 0, spent: false }))),
  get('/api/issues/:key/work-log', forIssue((issue, ctx) => workLogOf(ctx, issue.key))),
  get('/api/attachments', () => json([])),
];
