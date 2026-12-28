/* The reads that find things: the search page, the go-to box and the dreams list. */

import type { Dream, GoToAnswer, Issue, SearchHit, SearchMatch, SearchResult } from '../../../types';
import { cardOf } from '../cards';
import { countOf, holds, numbersOf, withinDates } from '../filters';
import { badRequest, get, json, type Route } from '../router';
import type { DemoState } from '../state';

const GO_TO_ROWS = 50;

/** Which of an issue's words hold `q`, in the order the page names them. */
function matchedWords(state: DemoState, issue: Issue, q: string): SearchMatch[] {
  if (q === '') return [];
  const comments = state.comments[issue.key] ?? [];
  const matched: SearchMatch[] = [];
  if (holds(issue.title, q)) matched.push('title');
  if (holds(issue.description, q)) matched.push('description');
  if (holds(issue.specification, q)) matched.push('specification');
  if (comments.some((comment) => holds(comment.body, q))) matched.push('comment');
  return matched;
}

/** The demo's own refusal: it searches by words only, with no HQL of its own
    to parse - a second grammar in the page would be one nothing keeps equal
    to the server's. */
const HQL_REFUSAL = 'the demo searches by words only - HQL needs a running Hatch';

function searchHits(state: DemoState, query: URLSearchParams): SearchResult {
  const q = (query.get('q') ?? '').trim();
  const projectIds = numbersOf(query, 'projectId');
  const type = query.get('type');
  const statusId = query.get('statusId');

  const hits: SearchHit[] = state.issues
    .filter((issue) => {
      if (projectIds.length > 0 && !projectIds.includes(issue.projectId)) return false;
      if (type !== null && issue.type !== type) return false;
      if (statusId !== null && issue.statusId !== Number(statusId)) return false;
      if (!withinDates(issue.createdAt, query.get('createdFrom'), query.get('createdTo'))) return false;
      return withinDates(issue.closedAt ?? null, query.get('closedFrom'), query.get('closedTo'));
    })
    .map((issue) => ({ issue, matched: matchedWords(state, issue, q) }))
    .filter(({ matched }) => q === '' || matched.length > 0)
    .sort((a, b) => Date.parse(b.issue.createdAt) - Date.parse(a.issue.createdAt))
    .map(({ issue, matched }) => ({
      card: cardOf(state, issue),
      createdAt: issue.createdAt,
      closedAt: issue.closedAt ?? null,
      matched,
      previousTitles: [],
    }));

  const offset = countOf(query, 'offset', 0);
  const limit = countOf(query, 'limit', hits.length);
  return {
    total: hits.length,
    hits: hits.slice(offset, offset + limit),
    readAs: q === '' ? null : 'text',
    hqlHint: null,
  };
}

function goTo(state: DemoState, query: URLSearchParams): GoToAnswer {
  const q = (query.get('q') ?? '').trim();
  const projectIds = numbersOf(query, 'projectId');
  const columns = new Map(state.statuses.map((status) => [status.id, status]));

  const found = state.issues.filter((issue) => {
    if (projectIds.length > 0 && !projectIds.includes(issue.projectId)) return false;
    const number = issue.key.slice(issue.key.lastIndexOf('-') + 1);
    const start = q.toLowerCase();
    return issue.key.toLowerCase().startsWith(start) || number.startsWith(start) || holds(issue.title, q);
  });
  // Most recently active first, as the server lists them; the same instant, the newer issue (the demo has no ids,
  // and a later key is a later issue).
  const numberOf = (key: string) => Number(key.slice(key.lastIndexOf('-') + 1));
  // The issue whose whole key was typed goes first, as it does on the server.
  const typed = q.replace('-', '').toLowerCase();
  const whole = (key: string) => key.replace('-', '').toLowerCase() === typed;
  found.sort(
    (a, b) =>
      Number(whole(b.key)) - Number(whole(a.key)) ||
      Date.parse(b.updatedAt) - Date.parse(a.updatedAt) ||
      numberOf(b.key) - numberOf(a.key),
  );

  return {
    rows: found.slice(0, GO_TO_ROWS).map((issue) => ({
      key: issue.key,
      projectKey: issue.projectKey,
      number: Number(issue.key.slice(issue.key.lastIndexOf('-') + 1)),
      type: issue.type,
      title: issue.title,
      outOfScope: false,
      statusId: issue.statusId,
      statusName: columns.get(issue.statusId)?.name ?? '',
      statusColor: columns.get(issue.statusId)?.color ?? '',
      activityAt: issue.updatedAt,
    })),
    more: found.length > GO_TO_ROWS,
  };
}

function dreamsPage(state: DemoState, query: URLSearchParams): { dreams: Dream[]; total: number } {
  const q = query.get('q') ?? '';
  const projectIds = numbersOf(query, 'projectId');
  const includeNoProject = query.get('includeNoProject') === 'true';
  const loose = query.get('loose') === 'true';
  const issueKey = query.get('issueKey');
  const remandedFromKey = query.get('remandedFromKey');

  const dreams = state.dreams
    .filter((dream) => {
      if (projectIds.length > 0) {
        const inScope = dream.projectId === null ? includeNoProject : projectIds.includes(dream.projectId);
        if (!inScope) return false;
      }
      if (q !== '' && !holds(dream.body, q)) return false;
      if (loose && dream.wovenInto.length > 0) return false;
      if (issueKey !== null && !dream.wovenInto.includes(issueKey)) return false;
      if (remandedFromKey !== null && !dream.remandedFrom.includes(remandedFromKey)) return false;
      return true;
    })
    .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt));

  const offset = countOf(query, 'offset', 0);
  const limit = countOf(query, 'limit', dreams.length);
  return { dreams: dreams.slice(offset, offset + limit), total: dreams.length };
}

export const routes: Route[] = [
  get('/api/search', ({ state, query }) =>
    query.get('mode')?.trim().toLowerCase() === 'hql' ? badRequest(HQL_REFUSAL) : json(searchHits(state, query)),
  ),
  get('/api/go-to', ({ state, query }) => json(goTo(state, query))),
  get('/api/dreams', ({ state, query }) => json(dreamsPage(state, query))),
  // The demo files no pitch, so the page is always empty, and so are its counts.
  get('/api/pitches', () => json({ pitches: [], total: 0 })),
  get('/api/pitches/sources', () => json({ sources: [] })),
];
