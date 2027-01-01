/* What a visitor can do in the demo, and what stops. Each write is made through
   the door, read back through the matching GET, and then the door is put up
   again - as a reload does - and the same path must read as the sample. */

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Ballot, Capability, Comment, Issue, IssueCard, IssueEvent, ServedCapability } from '../../../types';
import { resolveSample, sample } from '../../sample';
import { installDemoBackend } from '../install';

const now = new Date('2031-03-14T09:30:00Z');
const resolved = resolveSample(sample, now);
const pristine = JSON.stringify(sample);

const rejects = (): Promise<Response> => Promise.reject(new Error('the real fetch was reached'));
let restore: () => void = () => {};

/* GET /api/issues/:key/events answers newest first by its own clock, `at`,
   the way the real route does - so a write made here must date no earlier
   than the sample it lands beside. The system clock is pinned to `now`,
   the same moment the sample is resolved from, so `addEvent`'s real
   `nowIso()` (shared.ts) always sorts above it. */
function open(): void {
  restore();
  vi.setSystemTime(now);
  restore = installDemoBackend({ now, realFetch: rejects });
}

beforeEach(open);
afterEach(() => {
  restore();
  vi.useRealTimers();
});

async function send(method: string, path: string, body?: unknown): Promise<Response> {
  return fetch(path, body === undefined ? { method } : { method, body: JSON.stringify(body), headers: { 'Content-Type': 'application/json' } });
}

async function read<T>(path: string): Promise<T> {
  const res = await send('GET', path);
  expect(res.status, path).toBe(200);
  const body: T = await res.json();
  return body;
}

async function made<T>(method: string, path: string, body?: unknown): Promise<T> {
  const res = await send(method, path, body);
  expect(res.ok, `${method} ${path} gave ${res.status}`).toBe(true);
  const answer: T = await res.json();
  return answer;
}

async function refused(method: string, path: string, body: unknown, status: number): Promise<string> {
  const res = await send(method, path, body);
  expect(res.status, `${method} ${path}`).toBe(status);
  const answer: { error: string } = await res.json();
  return answer.error;
}

/** The cards in one column, in the order the board draws them. */
async function column(statusId: number): Promise<string[]> {
  return (await read<IssueCard[]>('/api/issues')).filter((card) => card.statusId === statusId).map((card) => card.key);
}

const cardOf = async (key: string): Promise<IssueCard> => {
  const card = (await read<IssueCard[]>('/api/issues')).find((candidate) => candidate.key === key);
  if (card === undefined) throw new Error(`no card ${key}`);
  return card;
};

const TODO = 4;
const IN_PROGRESS = 5;
const DONE = 7;

describe('moving a card', () => {
  it('keeps a card in another column on the next read, and a reload forgets it', async () => {
    const before = await cardOf('CAFE-38');
    expect(before.statusId).toBe(TODO);

    await made('POST', '/api/issues/CAFE-38/move', { statusId: IN_PROGRESS, fromStatusId: TODO });
    const after = await cardOf('CAFE-38');
    expect(after.statusId).toBe(IN_PROGRESS);
    expect(await column(IN_PROGRESS)).toContain('CAFE-38');
    expect(await column(TODO)).not.toContain('CAFE-38');
    expect((await read<Issue>('/api/issues/CAFE-38')).statusId).toBe(IN_PROGRESS);

    const events = await read<IssueEvent[]>('/api/issues/CAFE-38/events');
    expect(events[0]).toMatchObject({ kind: 'status_changed', actor: 'Ada Quasar', payload: { from: 'To Do', to: 'In Progress', fromId: TODO, toId: IN_PROGRESS } });
    expect(after.enteredColumnAt).toBe(events[0].at);

    open();
    expect(await cardOf('CAFE-38')).toEqual(before);
    expect((await read<IssueEvent[]>('/api/issues/CAFE-38/events'))[0].kind).not.toBe('status_changed');
  });

  it('lands between the two neighbours it is dropped between', async () => {
    // CAFE-11 is expedited, so the board draws it above the rest whatever its rank.
    expect((await column(TODO)).slice(0, 3)).toEqual(['CAFE-11', 'CAFE-9', 'CAFE-10']);

    await made('POST', '/api/issues/CAFE-38/move', { statusId: TODO, afterKey: 'CAFE-9', beforeKey: 'CAFE-10', fromStatusId: TODO });
    const placed = await column(TODO);
    expect(placed.slice(1, 4)).toEqual(['CAFE-9', 'CAFE-38', 'CAFE-10']);
    const [a, b, c] = await Promise.all(['CAFE-9', 'CAFE-38', 'CAFE-10'].map(cardOf));
    expect(b.rank).toBeGreaterThan(a.rank);
    expect(b.rank).toBeLessThan(c.rank);
    expect((await read<IssueEvent[]>('/api/issues/CAFE-38/events'))[0].kind).not.toBe('status_changed');
  });

  it('puts a card first, last, and after the last card when no neighbour is named', async () => {
    await made('POST', '/api/issues/CAFE-38/move', { statusId: TODO, beforeKey: 'CAFE-9' });
    expect((await column(TODO)).slice(0, 3)).toEqual(['CAFE-11', 'CAFE-38', 'CAFE-9']);
    await made('POST', '/api/issues/CAFE-9/move', { statusId: TODO });
    const placed = await column(TODO);
    expect(placed[placed.length - 1]).toBe('CAFE-9');
  });

  it('numbers a column again when its ranks grow too close, keeping the order', async () => {
    for (let i = 0; i < 60; i += 1) {
      await made('POST', '/api/issues/CAFE-38/move', { statusId: TODO, afterKey: 'CAFE-9', beforeKey: i % 2 === 0 ? 'CAFE-10' : 'CAFE-39' });
      await made('POST', '/api/issues/CAFE-39/move', { statusId: TODO, afterKey: 'CAFE-9', beforeKey: 'CAFE-38' });
    }
    const cards = (await read<IssueCard[]>('/api/issues')).filter((card) => card.statusId === TODO);
    const ranks = cards.map((card) => card.rank).sort((a, b) => a - b);
    const byRank = [...cards].sort((a, b) => a.rank - b.rank).map((card) => card.key);
    expect(byRank.slice(byRank.indexOf('CAFE-9'), byRank.indexOf('CAFE-9') + 3)).toEqual(['CAFE-9', 'CAFE-39', 'CAFE-38']);
    for (let i = 1; i < ranks.length; i += 1) expect(ranks[i] - ranks[i - 1]).toBeGreaterThanOrEqual(0.001);
  });

  it('sets closedAt in a terminal column and takes it away out of one', async () => {
    await made('POST', '/api/issues/CAFE-38/move', { statusId: DONE });
    expect((await cardOf('CAFE-38')).closedAt).not.toBeNull();
    await made('POST', '/api/issues/CAFE-38/move', { statusId: TODO });
    expect((await cardOf('CAFE-38')).closedAt).toBeNull();
  });
});

describe('editing an issue', () => {
  it('keeps a new title, and a ticked box in the description and the Specification', async () => {
    const before = await read<Issue>('/api/issues/CAFE-6');
    const text = '- [ ] first\n- [x] second\n';
    await made('PATCH', '/api/issues/CAFE-6', { title: '  A better title  ', description: text.replace('[ ] first', '[x] first'), specification: text });

    const after = await read<Issue>('/api/issues/CAFE-6');
    expect(after.title).toBe('A better title');
    expect(after.description).toContain('- [x] first');
    expect(after.specification).toBe(text);
    expect((await cardOf('CAFE-6')).title).toBe('A better title');
    const events = await read<IssueEvent[]>('/api/issues/CAFE-6/events');
    expect(events.slice(0, 3).map((event) => event.kind).sort()).toEqual(['redescribed', 'respecified', 'retitled']);
    expect(events.find((event) => event.kind === 'retitled')?.payload).toEqual({ from: before.title, to: 'A better title' });

    open();
    expect(await read<Issue>('/api/issues/CAFE-6')).toEqual(before);
  });

  it('leaves a field alone that is null, and clears one that is empty', async () => {
    await made('PATCH', '/api/issues/CAFE-6', { dueAt: '2031-04-01T00:00:00Z', pullRequestUrl: 'https://forge.example.com/pr/9', title: null });
    const set = await read<Issue>('/api/issues/CAFE-6');
    expect(set.dueAt).toBe('2031-04-01T00:00:00.000Z');
    expect(set.pullRequestUrl).toBe('https://forge.example.com/pr/9');
    expect(set.title).toBe(resolved.issues.find((issue) => issue.key === 'CAFE-6')?.title);

    await made('PATCH', '/api/issues/CAFE-6', { dueAt: '', pullRequestUrl: '' });
    const cleared = await read<Issue>('/api/issues/CAFE-6');
    expect(cleared.dueAt).toBeNull();
    expect(cleared.pullRequestUrl).toBeNull();
    const kinds = (await read<IssueEvent[]>('/api/issues/CAFE-6/events')).map((event) => event.kind);
    expect(kinds).toContain('due_changed');
    expect(kinds).toContain('pull_request_changed');
  });

  it('moves an issue under another parent and tells both parents', async () => {
    await made('PATCH', '/api/issues/CAFE-38', { parentKey: 'CAFE-6' });
    expect((await read<Issue>('/api/issues/CAFE-6')).childKeys).toContain('CAFE-38');
    await made('PATCH', '/api/issues/CAFE-38', { parentKey: 'CAFE-9' });
    expect((await read<Issue>('/api/issues/CAFE-6')).childKeys).not.toContain('CAFE-38');
    expect((await read<Issue>('/api/issues/CAFE-9')).childKeys).toContain('CAFE-38');
    await made('PATCH', '/api/issues/CAFE-38', { parentKey: '' });
    expect((await read<Issue>('/api/issues/CAFE-9')).childKeys).not.toContain('CAFE-38');
    expect((await read<Issue>('/api/issues/CAFE-38')).parentKey).toBeNull();
  });

  it('changes the type, and refuses what the server refuses', async () => {
    await made('PATCH', '/api/issues/CAFE-38', { type: 'bug' });
    expect((await read<Issue>('/api/issues/CAFE-38')).type).toBe('bug');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { title: '   ' }, 400)).toBe('an issue needs a title');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { title: 'x'.repeat(301) }, 400)).toBe('a title is at most 300 characters');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { description: 'x'.repeat(200_001) }, 400)).toBe('a description is at most 200000 characters');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { type: 'todo' }, 400)).toContain('an issue is one of');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { parentKey: 'CAFE-999' }, 400)).toBe('there is no issue CAFE-999');
    expect(await refused('PATCH', '/api/issues/CAFE-2', { parentKey: 'CAFE-3' }, 400)).toContain('cannot sit under');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { pullRequestUrl: 'not a url' }, 400)).toContain('absolute');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { pullRequestUrl: 'ftp://example.com/x' }, 400)).toContain('absolute');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { statusId: DONE }, 403)).toBe('The demo does not do this.');
    expect(await refused('PATCH', '/api/issues/CAFE-38', { projectId: 2 }, 403)).toBe('The demo does not do this.');
    expect(await refused('PATCH', '/api/issues/CAFE-999', { title: 'x' }, 404)).toContain('CAFE-999');
  });
});

describe('a category', () => {
  it('is set, said in the history once, and left alone when it is the one held', async () => {
    const before = (await read<Issue>('/api/issues/CAFE-38')).category ?? 'none';
    const next = before === 'bug' ? 'feature' : 'bug';
    expect((await made<Issue>('PATCH', '/api/issues/CAFE-38', { category: next })).category).toBe(next);
    expect((await read<IssueCard[]>('/api/issues')).find((card) => card.key === 'CAFE-38')?.category).toBe(next);
    expect((await read<IssueEvent[]>('/api/issues/CAFE-38/events'))[0]).toMatchObject({ kind: 'category_changed', payload: { from: before, to: next } });

    await made('PATCH', '/api/issues/CAFE-38', { category: next });
    expect((await read<IssueEvent[]>('/api/issues/CAFE-38/events')).filter((e) => e.kind === 'category_changed')).toHaveLength(1);
    await made('PATCH', '/api/issues/CAFE-38', { title: 'Same category, new title' });
    expect((await read<Issue>('/api/issues/CAFE-38')).category).toBe(next);
  });

  it('refuses a name that is not one of the three, in the server\'s words', async () => {
    expect(await refused('PATCH', '/api/issues/CAFE-38', { category: 'Bug' }, 400)).toBe('"Bug" is not a category - feature, bug or none');
    expect(await refused('POST', '/api/issues', { projectId: 1, type: 'task', title: 'x', category: 'chore' }, 400)).toBe('"chore" is not a category - feature, bug or none');
  });

  it('files by the server\'s rule: the one named, else Bug for a bug, else the parent\'s, else none', async () => {
    await made('PATCH', '/api/issues/CAFE-2', { category: 'feature' });
    const file = (body: object) => made<Issue>('POST', '/api/issues', { projectId: 1, title: 'x', ...body });
    expect((await file({ type: 'task' })).category).toBe('none');
    expect((await file({ type: 'bug' })).category).toBe('bug');
    expect((await file({ type: 'task', parentKey: 'CAFE-2' })).category).toBe('feature');
    expect((await file({ type: 'bug', parentKey: 'CAFE-2' })).category).toBe('bug');
    expect((await file({ type: 'task', parentKey: 'CAFE-2', category: 'none' })).category).toBe('none');
    expect((await file({ type: 'task', category: 'feature' })).category).toBe('feature');
  });
});

describe('commenting', () => {
  it('shows a posted comment on the thread and in the history', async () => {
    const before = await read<Comment[]>('/api/issues/CAFE-6/comments');
    const comment = await made<Comment>('POST', '/api/issues/CAFE-6/comments', { body: 'Looks right to me.' });
    expect(comment).toMatchObject({ author: 'Ada Quasar', authorKind: 'person', kind: '', body: 'Looks right to me.' });

    const thread = await read<Comment[]>('/api/issues/CAFE-6/comments');
    expect(thread).toHaveLength(before.length + 1);
    expect(thread[thread.length - 1].id).toBe(comment.id);
    expect((await read<IssueEvent[]>('/api/issues/CAFE-6/events'))[0]).toMatchObject({ kind: 'commented', payload: null });

    const second = await made<Comment>('POST', '/api/issues/CAFE-7/comments', { body: 'And here.' });
    expect(second.id).toBe(comment.id + 1);

    open();
    expect(await read<Comment[]>('/api/issues/CAFE-6/comments')).toEqual(before);
  });

  it('refuses an empty comment, and any kind but a plain one', async () => {
    expect(await refused('POST', '/api/issues/CAFE-6/comments', { body: '  ' }, 400)).toBe('a comment needs something in it');
    expect(await refused('POST', '/api/issues/CAFE-6/comments', {}, 400)).toBe('a comment needs something in it');
    expect(await refused('POST', '/api/issues/CAFE-6/comments', { body: 'Which?', kind: 'question' }, 403)).toBe('The demo does not do this.');
    expect(await refused('POST', '/api/issues/CAFE-6/comments', { body: 'Yes.', kind: 'answer', answersId: 1001 }, 403)).toBe('The demo does not do this.');
    expect(await refused('POST', '/api/issues/CAFE-999/comments', { body: 'Hi' }, 404)).toContain('CAFE-999');
  });
});

describe('filing an issue', () => {
  it('puts a new card, keyed one past the highest, in the first column', async () => {
    const before = await read<IssueCard[]>('/api/issues');
    const issue = await made<Issue>('POST', '/api/issues', { projectId: 1, type: 'story', title: '  Oat milk  ', parentKey: 'CAFE-2', priority: 'expedited' });
    expect(issue).toMatchObject({ key: 'CAFE-42', title: 'Oat milk', type: 'story', statusId: 1, createdBy: 'Ada Quasar', parentKey: 'CAFE-2' });

    const cards = await read<IssueCard[]>('/api/issues');
    expect(cards).toHaveLength(before.length + 1);
    const card = cards.find((candidate) => candidate.key === 'CAFE-42');
    expect(card).toMatchObject({ statusId: 1, priorityOwn: 'expedited' });
    const draft = cards.filter((candidate) => candidate.statusId === 1 && candidate.key !== 'CAFE-42');
    expect(card?.rank).toBeGreaterThan(Math.max(...draft.map((other) => other.rank)));
    expect((await read<Issue>('/api/issues/CAFE-2')).childKeys).toContain('CAFE-42');
    expect((await read<IssueEvent[]>('/api/issues/CAFE-42/events'))[0]).toMatchObject({ kind: 'created', payload: { type: 'story', title: 'Oat milk' } });

    expect((await made<Issue>('POST', '/api/issues', { projectId: 1, type: 'task', title: 'Next' })).key).toBe('CAFE-43');

    open();
    expect((await send('GET', '/api/issues/CAFE-42')).status).toBe(404);
    expect(await read<IssueCard[]>('/api/issues')).toEqual(before);
  });

  it('refuses an empty title, an unknown type, a project that is not the demo\'s and a parent that is not there', async () => {
    expect(await refused('POST', '/api/issues', { projectId: 1, type: 'task', title: '   ' }, 400)).toBe('an issue needs a title');
    expect(await refused('POST', '/api/issues', { projectId: 1, type: 'task' }, 400)).toBe('an issue needs a title');
    expect(await refused('POST', '/api/issues', { projectId: 1, type: 'todo', title: 'x' }, 400)).toContain('an issue is one of');
    expect(await refused('POST', '/api/issues', { projectId: 9, type: 'task', title: 'x' }, 400)).toBe('there is no project 9');
    expect(await refused('POST', '/api/issues', { projectId: 1, type: 'task', title: 'x', parentKey: 'CAFE-999' }, 400)).toBe('there is no issue CAFE-999');
  });
});

describe('the refusals of a move', () => {
  it('names an unknown column, and a card that has left its column', async () => {
    expect(await refused('POST', '/api/issues/CAFE-38/move', { statusId: 99 }, 400)).toBe('there is no column 99');
    expect(await refused('POST', '/api/issues/CAFE-38/move', { statusId: DONE, fromStatusId: IN_PROGRESS }, 409)).toBe('CAFE-38 is in To Do now - nothing moved');
    expect(await refused('POST', '/api/issues/CAFE-999/move', { statusId: DONE }, 404)).toContain('CAFE-999');
    expect(await refused('POST', '/api/issues/CAFE-38/move', { statusId: DONE, wipOverride: true }, 403)).toBe('The demo does not do this.');
    expect((await cardOf('CAFE-38')).statusId).toBe(TODO);
  });
});

describe('pulling in', () => {
  it('adds a to-do tied to the issue, numbered after the list\'s last', async () => {
    const issue = await made<Issue>('POST', '/api/lists/OPEN/todos', { title: 'Buy oat milk', filedFromKey: 'CAFE-6' });
    expect(issue.key).toBe('OPEN-5');
    expect(issue.title).toBe('Buy oat milk');

    const tied = await read<Issue>('/api/issues/CAFE-6');
    expect(tied.todos).toContainEqual({ key: 'OPEN-5', title: 'Buy oat milk', state: 'open', listKey: 'OPEN', listName: 'Opening checklist', links: ['pulled-in'] });
    expect((await made<Issue>('POST', '/api/lists/LATER/todos', { title: 'Later', filedFromKey: 'CAFE-6' })).key).toBe('LATER-3');

    open();
    expect((await read<Issue>('/api/issues/CAFE-6')).todos ?? []).toEqual(resolved.issues.find((candidate) => candidate.key === 'CAFE-6')?.todos ?? []);
  });

  it('refuses an empty title, a list that is not there and an issue that is not there', async () => {
    expect(await refused('POST', '/api/lists/OPEN/todos', { title: ' ', filedFromKey: 'CAFE-6' }, 400)).toBe('a todo needs a title');
    expect(await refused('POST', '/api/lists/NOPE/todos', { title: 'x', filedFromKey: 'CAFE-6' }, 404)).toContain('NOPE');
    expect(await refused('POST', '/api/lists/OPEN/todos', { title: 'x', filedFromKey: 'CAFE-999' }, 400)).toBe('there is no issue CAFE-999');
  });
});

describe('an ambition\'s capabilities', () => {
  const path = '/api/issues/CAFE-1/capabilities';

  it('adds one last, edits it, names it, and takes it away', async () => {
    const before = await read<Capability[]>(path);
    const added = await made<Capability>('POST', path, { statement: 'A drink can be paid for', howToTell: 'Pay for one', name: 'Paying' });
    expect(added).toMatchObject({ position: before.length + 1, name: 'Paying', shortName: 'Paying', servedBy: [], state: 'not_checked' });
    expect(added.id).toBeGreaterThan(Math.max(...before.map((capability) => capability.id)));
    expect(await read<Capability[]>(path)).toHaveLength(before.length + 1);

    const edited = await made<Capability>('PATCH', `${path}/${added.id}`, { statement: 'A drink can be paid for in one step', name: '' });
    expect(edited).toMatchObject({ statement: 'A drink can be paid for in one step', howToTell: 'Pay for one', name: null, shortName: 'A drink can be paid for in one step' });

    const gone = await send('DELETE', `${path}/${before[0].id}`);
    expect(gone.status).toBe(204);
    const left = await read<Capability[]>(path);
    expect(left.map((capability) => capability.position)).toEqual(left.map((_, index) => index + 1));
    expect(left.some((capability) => capability.id === before[0].id)).toBe(false);

    const kinds = (await read<IssueEvent[]>('/api/issues/CAFE-1/events')).map((event) => event.kind);
    expect(kinds.slice(0, 3)).toEqual(['capability_removed', 'capability_edited', 'capability_added']);

    open();
    expect(await read<Capability[]>(path)).toEqual(before);
  });

  it('puts them in the order given, every one once', async () => {
    const before = await read<Capability[]>(path);
    const ids = before.map((capability) => capability.id).reverse();
    const moved = await made<Capability[]>('PUT', `${path}/order`, { ids });
    expect(moved.map((capability) => capability.id)).toEqual(ids);
    expect((await read<Capability[]>(path)).map((capability) => capability.position)).toEqual([1, 2, 3, 4, 5]);

    expect(await refused('PUT', `${path}/order`, { ids: ids.slice(1) }, 400)).toContain('every capability once');
    expect(await refused('PUT', `${path}/order`, { ids: [...ids.slice(1), ids[1]] }, 400)).toContain('every capability once');
  });

  it('says which epics serve a capability', async () => {
    const served = await made<ServedCapability[]>('PUT', '/api/issues/CAFE-2/serves', { capabilityIds: [1, 5] });
    expect(served.map((row) => row.capabilityId)).toEqual([1, 5]);
    expect((await read<ServedCapability[]>('/api/issues/CAFE-2/serves')).map((row) => row.capabilityId)).toEqual([1, 5]);
    expect((await read<Capability[]>(path)).find((capability) => capability.id === 2)?.servedBy).toEqual([]);
    expect((await read<Capability[]>(path)).find((capability) => capability.id === 5)?.servedBy).toEqual(['CAFE-2', 'CAFE-18']);

    open();
    expect((await read<ServedCapability[]>('/api/issues/CAFE-2/serves')).map((row) => row.capabilityId)).toEqual([1, 2]);
  });

  it('refuses a missing line, a long name, a capability that is not there, and an issue that is not an ambition', async () => {
    expect(await refused('POST', path, { statement: '', howToTell: 'x' }, 400)).toBe('a capability needs a statement');
    expect(await refused('POST', path, { statement: 'x', howToTell: ' ' }, 400)).toBe('a capability needs a way to tell');
    expect(await refused('POST', path, { statement: 'x', howToTell: 'y', name: 'n'.repeat(61) }, 400)).toBe('a name is at most 60 characters');
    expect(await refused('PATCH', `${path}/999`, { statement: 'x' }, 404)).toContain('999');
    expect(await refused('POST', '/api/issues/CAFE-2/capabilities', { statement: 'x', howToTell: 'y' }, 400)).toBe('CAFE-2 is not an ambition');
    expect(await refused('PUT', '/api/issues/CAFE-2/serves', { capabilityIds: [999] }, 400)).toBe('there is no capability 999');
  });
});

describe('the day to look again', () => {
  const path = '/api/issues/CAFE-32/look-again';
  const parkedOn = async (key: string) => (await read<Issue>(`/api/issues/${key}`)).parked;

  it('holds one parked ticket with a day, the day before today', async () => {
    const cards = (await read<IssueCard[]>('/api/issues')).filter((card) => card.parked?.lookAgainOn != null);

    expect(cards.map((card) => [card.key, card.parked?.lookAgainOn])).toEqual([['CAFE-32', '2031-03-13']]);
    expect(await parkedOn('CAFE-32')).toMatchObject({ pause: 'own', lookAgainOn: '2031-03-13', waitsFor: { issueKey: 'CAFE-32' } });

    const due = (await read<Ballot>('/api/ballot')).questions.filter((entry) => entry.lookAgain);
    expect(due.map((entry) => entry.lookAgain?.key)).toEqual(['CAFE-32']);
  });

  it('sets a day, answers the whole issue, writes one event, and a reload forgets it', async () => {
    const issue = await made<Issue>('PUT', path, { on: '2031-04-02' });

    expect(issue.key).toBe('CAFE-32');
    expect(issue.parked?.lookAgainOn).toBe('2031-04-02');
    expect(await parkedOn('CAFE-32')).toMatchObject({ lookAgainOn: '2031-04-02' });
    const events = await read<IssueEvent[]>('/api/issues/CAFE-32/events');
    expect(events[0]).toMatchObject({ kind: 'look_again_changed', payload: { from: '2031-03-13', to: '2031-04-02' } });

    open();
    expect((await parkedOn('CAFE-32'))?.lookAgainOn).toBe('2031-03-13');
  });

  it('writes nothing where the day is the one it holds', async () => {
    await made('PUT', path, { on: '2031-03-13' });

    const events = await read<IssueEvent[]>('/api/issues/CAFE-32/events');
    expect(events.some((event) => event.kind === 'look_again_changed')).toBe(false);
  });

  it('clears with an empty day, and says nothing to clear twice', async () => {
    const cleared = await made<Issue>('PUT', path, { on: '' });
    expect(cleared.parked).not.toHaveProperty('lookAgainOn');

    await made('PUT', path, { on: '' });
    const events = await read<IssueEvent[]>('/api/issues/CAFE-32/events');
    expect(events.filter((event) => event.kind === 'look_again_changed')).toHaveLength(1);
    expect(events[0].payload).toEqual({ from: '2031-03-13', to: null });
  });

  it('refuses in the controller\'s words and order', async () => {
    expect(await refused('PUT', path, { on: 'next week' }, 400)).toBe('"next week" is not a day to look again - write it as a date, like 2026-09-12');
    expect(await refused('PUT', path, { on: '2031-04-02T10:00' }, 400)).toBe(
      '"2031-04-02T10:00" has a time of day - a day to look again is a date, like 2026-09-12',
    );
    expect(await refused('PUT', '/api/issues/CAFE-999/look-again', { on: '2031-04-02' }, 404)).toContain('CAFE-999');
    expect(await refused('PUT', path, { on: '2031-03-12' }, 400)).toBe('2031-03-12 is before today, so it is not a day to look again');
    expect(await refused('PUT', '/api/issues/CAFE-6/look-again', { on: '2031-04-02' }, 409)).toBe(
      'CAFE-6 is not parked, so there is no day to look again',
    );
    expect(await refused('PUT', '/api/issues/CAFE-24/look-again', { on: '2031-04-02' }, 409)).toBe(
      'CAFE-24 is not paused by a question of its own - the day to look again is set on the ticket that waits for the question',
    );
  });
});

describe('what stays refused', () => {
  it('answers the polite 403 to every other write, never a 401', async () => {
    const asks: [string, string][] = [
      ['PUT', '/api/issues/CAFE-6/assignee'],
      ['PUT', '/api/issues/CAFE-6/priority'],
      ['PUT', '/api/issues/CAFE-6/design'],
      ['PUT', '/api/issues/CAFE-6/trunk-fix'],
      ['PUT', '/api/issues/CAFE-6/express'],
      ['POST', '/api/issues/CAFE-6/hold'],
      ['POST', '/api/issues/CAFE-6/stall'],
      ['POST', '/api/issues/CAFE-6/dependencies'],
      ['DELETE', '/api/issues/CAFE-6'],
      ['POST', '/api/issues/bulk'],
      ['POST', '/api/issues/CAFE-6/remand'],
      ['POST', '/api/issues/CAFE-6/split'],
      ['PUT', '/api/issues/CAFE-6/split-request'],
      ['DELETE', '/api/issues/CAFE-6/split-request'],
      ['POST', '/api/projects'],
      ['PUT', '/api/settings'],
      ['POST', '/api/runners'],
    ];
    for (const [method, path] of asks) {
      const res = await send(method, path, { statusId: 1 });
      expect(res.status, `${method} ${path}`).toBe(403);
      expect(await res.json()).toEqual({ error: 'The demo does not do this.' });
    }
  });
});

describe('the sample', () => {
  it('is the same after every write has been made', async () => {
    await made('POST', '/api/issues/CAFE-38/move', { statusId: DONE });
    await made('PATCH', '/api/issues/CAFE-6', { title: 'Changed', description: 'x' });
    await made('POST', '/api/issues/CAFE-6/comments', { body: 'Hi' });
    await made('POST', '/api/issues', { projectId: 1, type: 'task', title: 'New' });
    await made('POST', '/api/lists/OPEN/todos', { title: 'Pulled', filedFromKey: 'CAFE-6' });
    await made('POST', '/api/issues/CAFE-1/capabilities', { statement: 'a', howToTell: 'b' });
    await made('PUT', '/api/issues/CAFE-2/serves', { capabilityIds: [] });
    await made('PATCH', '/api/issues/CAFE-38', { parentKey: 'CAFE-6' });
    expect(JSON.stringify(sample)).toBe(pristine);
  });

  it('is what a second door reads, however much the first was written', async () => {
    const before = await read<unknown>('/api/issues/CAFE-6/events');
    await made('POST', '/api/issues/CAFE-6/comments', { body: 'Hi' });
    open();
    expect(await read<unknown>('/api/issues/CAFE-6/events')).toEqual(before);
  });
});
