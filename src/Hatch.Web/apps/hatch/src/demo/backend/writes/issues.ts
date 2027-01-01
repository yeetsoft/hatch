/* The writes on an issue: move it, edit it, file a new one. The checks and the
   sentences are IssuesController's own, so a refusal reads as the server's. */

import { categoryAtFiling } from '../../../lib/category';
import type { Category, Issue, IssueEventKind, IssueType } from '../../../types';
import { blankIssue, PROJECT_ID } from '../../sample/build';
import { badRequest, conflict, json, NOT_DONE, notFound, refuse, write, type Route, type RouteContext } from '../router';
import { columnsOf } from '../reads/columns';
import { issueBody } from '../reads/issues';
import { parkedOf } from '../cards';
import type { DemoState } from '../state';
import { asRecord, intField, textField } from './body';
import { addEvent, issueOf, nowIso, numberOf, withIssue } from './shared';

const BOARD_TYPES: IssueType[] = ['work', 'ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'story', 'task', 'bug'];
const MAX_TITLE = 300;
const MAX_TEXT = 200_000;
const STEP = 10;
const TOO_CLOSE = 0.001;

function boardType(text: string | null): IssueType | null {
  return BOARD_TYPES.find((type) => type === text) ?? null;
}

// ---- Moving ----

/** The cards in a column other than `moving`, by rank. */
function columnOf(state: DemoState, statusId: number, moving: Issue): Issue[] {
  return state.issues.filter((issue) => issue.statusId === statusId && issue !== moving).sort((a, b) => a.rank - b.rank);
}

/** Puts `moving` at its place among `others` and ranks it there: halfway
    between its neighbours, or a step past the last. A column whose ranks have
    grown too close to tell apart is numbered again in tens. */
function place(moving: Issue, others: Issue[], afterKey: string | null, beforeKey: string | null): void {
  const after = others.findIndex((issue) => issue.key === afterKey);
  const before = others.findIndex((issue) => issue.key === beforeKey);
  const at = after >= 0 ? after + 1 : before >= 0 ? before : others.length;
  const previous = others[at - 1];
  const next = others[at];

  if (previous !== undefined && next !== undefined) moving.rank = (previous.rank + next.rank) / 2;
  else if (previous !== undefined) moving.rank = previous.rank + STEP;
  else if (next !== undefined) moving.rank = next.rank - STEP;
  else moving.rank = STEP;

  const ordered = [...others.slice(0, at), moving, ...others.slice(at)];
  const crowded = ordered.some((issue, index) => index > 0 && issue.rank - ordered[index - 1].rank < TOO_CLOSE);
  if (crowded) ordered.forEach((issue, index) => (issue.rank = (index + 1) * STEP));
}

function move(issue: Issue, ctx: RouteContext): Response {
  const { state, body } = ctx;
  if (asRecord(body)?.wipOverride === true) return refuse(NOT_DONE);

  const statusId = intField(body, 'statusId') ?? 0;
  const to = state.statuses.find((status) => status.id === statusId);
  if (to === undefined) return badRequest(`there is no column ${statusId}`);

  const from = state.statuses.find((status) => status.id === issue.statusId);
  const expected = intField(body, 'fromStatusId');
  if (expected !== null && issue.statusId !== expected) {
    return conflict(`${issue.key} is in ${from?.name ?? 'another column'} now - nothing moved`);
  }

  const now = nowIso();
  if (issue.statusId !== to.id) {
    addEvent(state, issue.key, 'status_changed', { from: from?.name ?? null, to: to.name, fromId: issue.statusId, toId: to.id }, now);
    issue.statusId = to.id;
    issue.updatedAt = now;
    if (!to.isTerminal) issue.closedAt = null;
    else if (from?.isTerminal !== true) issue.closedAt = now;
  }
  place(issue, columnOf(state, to.id, issue), textField(body, 'afterKey'), textField(body, 'beforeKey'));
  return json(issue);
}

// ---- Editing ----

/** Something a patch may not do, said in the server's words, or null. */
function invalidText(title: string | null, description: string | null, specification: string | null): string | null {
  if (title !== null && title.trim() === '') return 'an issue needs a title';
  if (title !== null && title.trim().length > MAX_TITLE) return `a title is at most ${MAX_TITLE} characters`;
  if (description !== null && description.length > MAX_TEXT) return `a description is at most ${MAX_TEXT} characters`;
  if (specification !== null && specification.length > MAX_TEXT) return `a specification is at most ${MAX_TEXT} characters`;
  return null;
}

/** A date the body gave: `''` clears, else it must read as a date. `undefined` is "say nothing". */
function dateOf(text: string | null): string | null | undefined | 'bad' {
  if (text === null) return undefined;
  if (text === '') return null;
  const parsed = new Date(text);
  return Number.isNaN(parsed.getTime()) ? 'bad' : parsed.toISOString();
}

function isAbsoluteWebUrl(text: string): boolean {
  try {
    const url = new URL(text);
    return url.protocol === 'http:' || url.protocol === 'https:';
  } catch {
    return false;
  }
}

/** Whether `key` stands at or below `ancestor`, by the parents. */
function isBelow(state: DemoState, key: string, ancestor: string): boolean {
  let at: string | null | undefined = key;
  for (let steps = 0; at !== null && at !== undefined && steps <= state.issues.length; steps += 1) {
    if (at === ancestor) return true;
    at = issueOf(state, at)?.parentKey;
  }
  return false;
}

function withoutChild(state: DemoState, parentKey: string | null, key: string): void {
  const parent = parentKey === null ? undefined : issueOf(state, parentKey);
  if (parent !== undefined) parent.childKeys = parent.childKeys.filter((child) => child !== key);
}

/** The category a name stands for, or null for anything that is not exactly one of the three. */
function categoryOf(name: string): Category | null {
  return name === 'feature' || name === 'bug' || name === 'none' ? name : null;
}

const unknownCategory = (name: string): string => `"${name}" is not a category - feature, bug or none`;

function patch(issue: Issue, ctx: RouteContext): Response {
  const { state, body } = ctx;
  // A column, a project and a WIP override each have a door of their own, and the demo has shut it.
  if (intField(body, 'statusId') !== null || intField(body, 'projectId') !== null) return refuse(NOT_DONE);
  if (asRecord(body)?.wipOverride === true) return refuse(NOT_DONE);

  const title = textField(body, 'title');
  const description = textField(body, 'description');
  const specification = textField(body, 'specification');
  const typeText = textField(body, 'type');
  const parentKey = textField(body, 'parentKey');
  const filedFromKey = textField(body, 'filedFromKey');
  const readyAt = dateOf(textField(body, 'readyAt'));
  const dueAt = dateOf(textField(body, 'dueAt'));
  const pullRequestUrl = textField(body, 'pullRequestUrl');
  const categoryText = textField(body, 'category');

  const text = invalidText(title, description, specification);
  if (text !== null) return badRequest(text);
  const type = boardType(typeText);
  if (typeText !== null && type === null) {
    return badRequest(`an issue is one of ${BOARD_TYPES.join(', ')} - not "${typeText}"`);
  }
  if (parentKey !== null && parentKey !== '') {
    if (issueOf(state, parentKey) === undefined) return badRequest(`there is no issue ${parentKey}`);
    if (isBelow(state, parentKey, issue.key)) return badRequest(`${issue.key} cannot sit under ${parentKey}`);
  }
  if (filedFromKey !== null && filedFromKey !== '') {
    if (issueOf(state, filedFromKey) === undefined) return badRequest(`there is no issue ${filedFromKey}`);
    if (filedFromKey === issue.key) return badRequest(`${issue.key} cannot be filed from itself`);
  }
  if (categoryText !== null && categoryOf(categoryText) === null) return badRequest(unknownCategory(categoryText));
  if (readyAt === 'bad') return badRequest('readyAt is not a date');
  if (dueAt === 'bad') return badRequest('dueAt is not a date');
  if (pullRequestUrl !== null && pullRequestUrl !== '' && !isAbsoluteWebUrl(pullRequestUrl)) {
    return badRequest('a pull request is an absolute http or https URL');
  }

  const now = nowIso();
  let changed = false;
  const note = (kind: IssueEventKind, from: unknown, to: unknown): void => {
    addEvent(state, issue.key, kind, { from, to }, now);
    changed = true;
  };

  if (title !== null && title.trim() !== issue.title) {
    note('retitled', issue.title, title.trim());
    issue.title = title.trim();
  }
  if (description !== null && description !== issue.description) {
    note('redescribed', issue.description, description);
    issue.description = description;
  }
  if (specification !== null && specification !== issue.specification) {
    note('respecified', issue.specification, specification);
    issue.specification = specification;
  }
  if (type !== null && type !== issue.type) {
    note('retyped', issue.type, type);
    issue.type = type;
  }
  const category = categoryText === null ? null : categoryOf(categoryText);
  if (category !== null && category !== (issue.category ?? 'none')) {
    note('category_changed', issue.category ?? 'none', category);
    issue.category = category;
  }
  if (parentKey !== null) {
    const next = parentKey === '' ? null : parentKey;
    if (next !== issue.parentKey) {
      note('parent_changed', issue.parentKey, next);
      withoutChild(state, issue.parentKey, issue.key);
      const parent = next === null ? undefined : issueOf(state, next);
      if (parent !== undefined) parent.childKeys = [...parent.childKeys, issue.key];
      issue.parentKey = next;
    }
  }
  if (filedFromKey !== null) {
    const next = filedFromKey === '' ? null : filedFromKey;
    if (next !== (issue.filedFromKey ?? null)) {
      issue.filedFromKey = next;
      changed = true;
    }
  }
  if (readyAt !== undefined && readyAt !== issue.readyAt) {
    note('ready_changed', issue.readyAt, readyAt);
    issue.readyAt = readyAt;
  }
  if (dueAt !== undefined && dueAt !== issue.dueAt) {
    note('due_changed', issue.dueAt, dueAt);
    issue.dueAt = dueAt;
  }
  if (pullRequestUrl !== null) {
    const next = pullRequestUrl === '' ? null : pullRequestUrl;
    if (next !== issue.pullRequestUrl) {
      note('pull_request_changed', issue.pullRequestUrl, next);
      issue.pullRequestUrl = next;
    }
  }
  if (changed) issue.updatedAt = now;
  return json(issue);
}

// ---- Filing ----

function create(ctx: RouteContext): Response {
  const { state, body } = ctx;
  const title = (textField(body, 'title') ?? '').trim();
  const description = textField(body, 'description') ?? '';
  const typeText = textField(body, 'type');

  if (title === '') return badRequest('an issue needs a title');
  const text = invalidText(title, description, null);
  if (text !== null) return badRequest(text);
  const type = boardType(typeText);
  if (type === null) return badRequest(`an issue is one of ${BOARD_TYPES.join(', ')} - not "${typeText ?? ''}"`);

  const projectId = intField(body, 'projectId');
  if (projectId !== PROJECT_ID) return badRequest(`there is no project ${projectId ?? 0}`);

  const parentKey = textField(body, 'parentKey');
  const parent = parentKey === null || parentKey === '' ? undefined : issueOf(state, parentKey);
  if (parentKey !== null && parentKey !== '' && parent === undefined) return badRequest(`there is no issue ${parentKey}`);

  const categoryText = textField(body, 'category');
  if (categoryText !== null && categoryOf(categoryText) === null) return badRequest(unknownCategory(categoryText));

  const readyAt = dateOf(textField(body, 'readyAt'));
  const dueAt = dateOf(textField(body, 'dueAt'));
  if (readyAt === 'bad') return badRequest('readyAt is not a date');
  if (dueAt === 'bad') return badRequest('dueAt is not a date');

  const column = columnsOf(state)[0];
  if (column === undefined) return badRequest('there is no column 0');

  const priority = textField(body, 'priority');
  const own = priority === 'normal' || priority === 'expedited' || priority === 'emergency' || priority === 'low' || priority === 'economy' || priority === 'paused' ? priority : 'inherit';

  const now = nowIso();
  const last = state.issues.filter((issue) => issue.statusId === column.id).reduce((top, issue) => Math.max(top, issue.rank), 0);
  const number = state.issues.reduce((top, issue) => Math.max(top, numberOf(issue.key)), 0) + 1;
  const issue = blankIssue({
    key: `${state.project.key}-${number}`,
    projectKey: state.project.key,
    type,
    title,
    description,
    statusId: column.id,
    rank: last + STEP,
    parentKey: parent?.key ?? null,
    category: categoryAtFiling(categoryText === null ? null : categoryOf(categoryText), type, parent === undefined ? null : parent.category ?? 'none'),
    readyAt: readyAt ?? null,
    dueAt: dueAt ?? null,
    createdBy: state.me.name,
    createdAt: now,
    updatedAt: now,
    priorityOwn: own,
    priority: own === 'inherit' ? 'normal' : own,
    expedited: own === 'expedited' || own === 'emergency',
  });

  state.issues.push(issue);
  if (parent !== undefined) parent.childKeys = [...parent.childKeys, issue.key];
  addEvent(state, issue.key, 'created', { type, title }, now);
  return json(issue, 201);
}

/** `2026-09-12` as a real calendar day, and nothing else. */
function isDay(text: string): boolean {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(text);
  if (match === null) return false;
  const at = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])));
  return at.toISOString().slice(0, 10) === text;
}

/* The day to look at a parked ticket again, with the checks, the sentences and the order of
   IssueLookAgainController. An empty `on` clears it, and is never refused. Today is the UTC date. */
function lookAgain(ctx: RouteContext): Response {
  const { state, body } = ctx;
  const on = (textField(body, 'on') ?? '').trim();
  const clearing = on === '';
  if (!clearing && !isDay(on)) {
    return /^\d{4}-\d{2}-\d{2}[T ]/.test(on)
      ? badRequest(`"${on}" has a time of day - a day to look again is a date, like 2026-09-12`)
      : badRequest(`"${on}" is not a day to look again - write it as a date, like 2026-09-12`);
  }

  const key = ctx.params.key;
  const issue = issueOf(state, key);
  if (issue === undefined) return notFound(`There is no issue ${key}.`);

  const at = nowIso();
  const held = state.lookAgain[key];
  if (clearing) {
    if (held !== undefined) {
      delete state.lookAgain[key];
      addEvent(state, key, 'look_again_changed', { from: held, to: null }, at);
      issue.updatedAt = at;
    }
    return json(issueBody(issue, ctx));
  }

  const parked = parkedOf(state, issue);
  if (parked === null) return conflict(`${key} is not parked, so there is no day to look again`);
  if (parked.pause !== 'own' || !parked.waitsFor) {
    return conflict(
      `${key} is not paused by a question of its own - the day to look again is set on the ticket that waits for the question`,
    );
  }

  if (on !== held) {
    if (on < at.slice(0, 10)) return badRequest(`${on} is before today, so it is not a day to look again`);
    state.lookAgain[key] = on;
    addEvent(state, key, 'look_again_changed', { from: held ?? null, to: on }, at);
    issue.updatedAt = at;
  }
  return json(issueBody(issue, ctx));
}

export const routes: Route[] = [
  write('POST', '/api/issues/:key/move', withIssue(move)),
  write('PATCH', '/api/issues/:key', withIssue(patch)),
  write('PUT', '/api/issues/:key/look-again', lookAgain),
  write('POST', '/api/issues', create),
];
