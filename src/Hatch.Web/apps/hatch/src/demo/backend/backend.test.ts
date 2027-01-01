/* What the door does and what the answers are: a request outside `/api/` goes
   through, one under it never does, nothing is ever a 401, the real client
   reads through it, and the filters narrow. */

import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { getBoard, getGooseRun, getIssue, createProject } from '../../api/client';
import { HttpError } from '../../lib/errors';
import type { Board, Issue, IssueCard, Question } from '../../types';
import { resolveSample, sample } from '../sample';
import { installDemoBackend } from './install';
import { parkedOf, splitLineageOf } from './cards';
import { createDemoState } from './state';
import { readPaths } from './clientReads';

const now = new Date('2031-03-14T09:30:00Z');
const resolved = resolveSample(sample, now);

type Seen = [input: string | URL | Request, init: RequestInit | undefined];
let seen: Seen[] = [];
let restore: () => void = () => {};

const recording = (input: string | URL | Request, init?: RequestInit): Promise<Response> => {
  seen.push([input, init]);
  return Promise.resolve(new Response('real'));
};

beforeEach(() => {
  seen = [];
  restore = installDemoBackend({ now, realFetch: recording });
});

afterEach(() => restore());

async function read<T>(path: string): Promise<T> {
  const res = await fetch(path);
  expect(res.status, path).toBe(200);
  const body: T = await res.json();
  return body;
}

describe('the door', () => {
  it('sends a request outside /api/ to the real fetch with the same arguments', async () => {
    const url = new URL('https://example.com/app.js');
    const request = new Request('https://example.com/api-docs');
    const init = { method: 'POST', body: 'x' };
    await fetch('/assets/app.js');
    await fetch('/apiary', init);
    await fetch(url);
    await fetch(request);
    await fetch('https://example.com/other/api/board');

    expect(seen).toHaveLength(5);
    expect(seen[0]).toEqual(['/assets/app.js', undefined]);
    expect(seen[1][0]).toBe('/apiary');
    expect(seen[1][1]).toBe(init);
    expect(seen[2][0]).toBe(url);
    expect(seen[3][0]).toBe(request);
    expect(seen[4][0]).toBe('https://example.com/other/api/board');
  });

  it('never sends a request under /api/ to the real fetch', async () => {
    const asks: [string, string][] = [
      ['GET', '/api/board'],
      ['GET', '/api/issues/CAFE-1'],
      ['GET', '/api/no-such-thing'],
      ['POST', '/api/issues'],
      ['PATCH', '/api/issues/CAFE-1'],
      ['DELETE', '/api/projects/1'],
      ['PUT', '/api/settings'],
      ['POST', '/api/ui-logs'],
      ['GET', '/api/ui-logs'],
      ['GET', 'https://example.com/api/board?x=1#top'],
    ];
    for (const [method, path] of asks) await fetch(path, { method });
    await fetch(new URL('https://example.com/api/board'));
    await fetch(new Request('https://example.com/api/board', { method: 'DELETE' }));
    expect(seen).toEqual([]);
  });

  it('takes the method from init, then the request, else GET', async () => {
    expect((await fetch('/api/issues')).status).toBe(200);
    expect((await fetch('/api/projects', { method: 'post' })).status).toBe(403);
    expect((await fetch(new Request('https://example.com/api/projects', { method: 'POST' }))).status).toBe(403);
    expect((await fetch(new Request('https://example.com/api/issues', { method: 'POST' }), { method: 'GET' })).status).toBe(200);
  });

  it('puts the fetch it found back', () => {
    restore();
    const original = globalThis.fetch;
    const putBack = installDemoBackend({ now, realFetch: recording });
    expect(globalThis.fetch).not.toBe(original);
    putBack();
    expect(globalThis.fetch).toBe(original);
    restore = installDemoBackend({ now, realFetch: recording });
  });

  it('swallows /api/ui-logs, whatever the method', async () => {
    for (const method of ['GET', 'POST', 'PUT', 'DELETE']) {
      const res = await fetch('/api/ui-logs', { method });
      expect(res.status, method).toBe(204);
    }
  });
});

describe('what it says', () => {
  it('is never a 401, and never pending_approval', async () => {
    const paths = [...readPaths().map((path) => path.replace('/x', '/CAFE-1')), '/api/nothing', '/api/issues/NOPE', '/api/'];
    for (const method of ['GET', 'POST', 'PUT', 'PATCH', 'DELETE']) {
      for (const path of paths) {
        const res = await fetch(path, { method });
        const text = await res.text();
        expect(res.status, `${method} ${path}`).not.toBe(401);
        expect(text, `${method} ${path}`).not.toContain('pending_approval');
      }
    }
  });

  it('refuses every write, and an unknown route, in words', async () => {
    for (const [method, path] of [['POST', '/api/projects'], ['DELETE', '/api/issues/CAFE-1'], ['PUT', '/api/projects/1/question-clock'], ['GET', '/api/nothing']]) {
      const res = await fetch(path, { method });
      expect(res.status).toBe(403);
      expect(await res.json()).toEqual({ error: 'The demo does not do this.' });
      expect(res.headers.get('Content-Type')).toContain('application/json');
    }
  });

  it('answers who the demo is, never signed out', async () => {
    expect(await read('/api/me')).toEqual(resolved.me);
    expect(await read('/api/auth/me')).toEqual({ grantId: 'demo-grant', personId: 'person-ada' });
    expect(await read('/api/hatch-revision')).toEqual({ revision: 'demo', sequence: 0, builtAt: null, client: null, cluster: null });
  });

  it('says an unknown issue or project is not there', async () => {
    for (const path of ['/api/issues/NOPE-1', '/api/issues/NOPE-1/comments', '/api/projects/999/report-note', '/api/projects/999/known-failures']) {
      const res = await fetch(path);
      expect(res.status, path).toBe(404);
      expect(typeof (await res.json()).error).toBe('string');
    }
  });
});

describe('the real client, through the backend', () => {
  it('reads the board', async () => {
    const board = await getBoard();
    expect(board.issues).toHaveLength(resolved.issues.length);
    expect(board.statuses.map((status) => status.name)).toEqual(resolved.statuses.map((status) => status.name));
    expect(board.at).toBe(now.toISOString());
    expect(board.wip?.slices.map((slice) => slice.limit)).toEqual([4, 2]);
    for (const slice of board.wip?.slices ?? []) {
      expect(slice.parked).toBeGreaterThan(0);
      expect(slice.parkedIssues.every((parked) => parked.why === 'it is human work')).toBe(true);
    }
    expect(board.pastHorizon).toEqual([]);
  });

  it('reads one issue', async () => {
    const issue = await getIssue('CAFE-1');
    // The read adds the four fields the sample does not hold: why the ticket is parked, here not at all,
    // whether a person's own work is ready, which this is not, the splits it was part of, none, and why
    // the board calls it stuck, which it does not.
    expect(issue).toEqual({
      ...resolved.issues.find((candidate) => candidate.key === 'CAFE-1'),
      parked: null,
      humanWorkState: null,
      splitLineage: [],
      stuck: null,
    });
  });

  it('throws an HttpError with the status and the sentence where a route is uncovered', async () => {
    for (const call of [() => getGooseRun(1), () => createProject({ key: 'ZZ', name: 'Zed' })]) {
      const error = await call().then(
        () => null,
        (failure: unknown) => failure,
      );
      expect(error).toBeInstanceOf(HttpError);
      if (error instanceof HttpError) {
        expect(error.status).toBe(403);
        expect(error.message).toBe('The demo does not do this.');
      }
    }
  });
});

describe('the issue filters', () => {
  const keys = async (query: string): Promise<string[]> => (await read<IssueCard[]>(`/api/issues${query}`)).map((card) => card.key);
  const sorted = (list: string[]) => [...list].sort();
  const expected = (test: (issue: Issue) => boolean) => sorted(resolved.issues.filter(test).map((issue) => issue.key));
  const underneath = (key: string): Issue[] => {
    const children = resolved.issues.filter((issue) => issue.parentKey === key);
    return [...children, ...children.flatMap((child) => underneath(child.key))];
  };

  it('answers every issue with no filter', async () => {
    expect(sorted(await keys(''))).toEqual(sorted(resolved.issues.map((issue) => issue.key)));
  });

  it('answers a page at a time: limit sets the size, offset skips, and past the end is empty', async () => {
    const all = await keys('');
    expect(all.length).toBeGreaterThan(4);
    expect(await keys('?limit=2')).toEqual(all.slice(0, 2));
    expect(await keys('?limit=2&offset=2')).toEqual(all.slice(2, 4));
    expect(await keys(`?offset=${all.length}`)).toEqual([]);
    expect(await keys(`?limit=2&offset=${all.length + 10}`)).toEqual([]);
  });

  it('narrows by type', async () => {
    const epics = await keys('?type=epic');
    expect(epics.length).toBeGreaterThan(0);
    expect(sorted(epics)).toEqual(expected((issue) => issue.type === 'epic'));
  });

  it('narrows by status', async () => {
    const id = resolved.statuses[3].id;
    expect(sorted(await keys(`?statusId=${id}`))).toEqual(expected((issue) => issue.statusId === id));
  });

  it('narrows by project, and repeated ids', async () => {
    const id = resolved.project.id;
    expect(await keys(`?projectId=${id + 100}`)).toEqual([]);
    expect(await keys(`?projectId=${id + 100}&projectId=${id}`)).toHaveLength(resolved.issues.length);
  });

  it('reads a present but empty parentKey as no parent, and an absent one as no filter', async () => {
    const roots = await keys('?parentKey=');
    expect(roots.length).toBeGreaterThan(0);
    expect(sorted(roots)).toEqual(expected((issue) => issue.parentKey === null));
    expect(roots.length).toBeLessThan(resolved.issues.length);
  });

  it('narrows by parent, and by an ancestor at any depth but never the issue itself', async () => {
    const top = resolved.issues.find((issue) => issue.childKeys.length > 0 && underneath(issue.key).length > issue.childKeys.length);
    expect(top, 'the sample has an issue with grandchildren').toBeDefined();
    if (top === undefined) return;
    expect(sorted(await keys(`?parentKey=${top.key}`))).toEqual(sorted(top.childKeys));
    const below = sorted(underneath(top.key).map((issue) => issue.key));
    expect(sorted(await keys(`?ancestorKey=${top.key}`))).toEqual(below);
    expect(below).not.toContain(top.key);
  });

  it('finds text in the key, title, description or specification, ignoring case', async () => {
    const issue = resolved.issues.find((candidate) => candidate.description.length > 20);
    expect(issue).toBeDefined();
    if (issue === undefined) return;
    const word = issue.description.split(/\s+/).find((candidate) => candidate.length > 5) ?? issue.title;
    const found = await keys(`?text=${encodeURIComponent(word.toUpperCase())}`);
    expect(found).toContain(issue.key);
    expect(await keys('?text=zzzzqqqq')).toEqual([]);
    expect(await keys(`?text=${issue.key.toLowerCase()}`)).toContain(issue.key);
  });

  it('narrows by what an issue was filed from, and empty means from nothing', async () => {
    const from = resolved.issues.find((issue) => (issue.filedKeys ?? []).length > 0)?.key ?? 'CAFE-1';
    expect(sorted(await keys(`?filedFromKey=${from}`))).toEqual(expected((issue) => issue.filedFromKey === from));
    expect(sorted(await keys('?filedFromKey='))).toEqual(expected((issue) => !issue.filedFromKey));
  });

  it('answers cards, and ANDs the filters', async () => {
    const id = resolved.statuses[3].id;
    const both = await keys(`?type=story&statusId=${id}`);
    expect(sorted(both)).toEqual(expected((issue) => issue.type === 'story' && issue.statusId === id));
  });
});

describe('the cards', () => {
  it('carry no description, specification or child keys, and each field is named', async () => {
    const board = await read<Board>('/api/board');
    for (const card of board.issues) {
      expect(card).not.toHaveProperty('description');
      expect(card).not.toHaveProperty('specification');
      expect(card).not.toHaveProperty('childKeys');
      expect(card.aged).toBe(false);
    }
    const lone = await read<IssueCard[]>('/api/issues?type=epic');
    for (const card of lone) expect(card).not.toHaveProperty('description');
  });

  it('count the questions nobody has answered', async () => {
    const board = await read<Board>('/api/board');
    const counted = new Map(board.issues.map((card) => [card.key, card.openQuestions]));
    const open = (key: string) => resolved.questions.filter((q) => q.issueKey === key && q.answers.length === 0).length;
    expect(board.issues.some((card) => card.openQuestions > 0)).toBe(true);
    for (const issue of resolved.issues) expect(counted.get(issue.key), issue.key).toBe(open(issue.key));
    const answered = resolved.questions.find((q) => q.answers.length > 0);
    expect(answered, 'the sample has an answered question').toBeDefined();
  });

  it('give the open questions, or all of them with open=false', async () => {
    const key = resolved.questions[0].issueKey;
    const all = resolved.questions.filter((q) => q.issueKey === key);
    const open = all.filter((q) => q.answers.length === 0);
    expect((await read<Question[]>(`/api/issues/${key}/questions`)).map((q) => q.id)).toEqual(open.map((q) => q.id));
    expect((await read<Question[]>(`/api/issues/${key}/questions?open=false`)).map((q) => q.id)).toEqual(all.map((q) => q.id));
  });

  it('say when they entered their column, from the newest move into it', async () => {
    const board = await read<Board>('/api/board');
    for (const card of board.issues) {
      const move = (resolved.events[card.key] ?? []).find((event) => event.kind === 'status_changed' && event.payload?.toId === card.statusId);
      const issue = resolved.issues.find((candidate) => candidate.key === card.key);
      expect(card.enteredColumnAt, card.key).toBe(move?.at ?? issue?.createdAt);
    }
  });

  it('carry the time anything last happened on their issue', async () => {
    const board = await read<Board>('/api/board');
    for (const card of board.issues) {
      const issue = resolved.issues.find((candidate) => candidate.key === card.key);
      expect(card.activityAt, card.key).toBe(issue?.updatedAt);
    }
  });

  it('put columns in order, and an expedited card first in its column', async () => {
    const board = await read<Board>('/api/board');
    const place = new Map(resolved.statuses.map((status) => [status.id, status.sortOrder]));
    const orders = board.issues.map((card) => place.get(card.statusId) ?? -1);
    expect(orders).toEqual([...orders].sort((a, b) => a - b));

    let mixed = 0;
    for (const status of resolved.statuses) {
      const column = board.issues.filter((card) => card.statusId === status.id);
      const flags = column.map((card) => card.expedited);
      expect(flags, status.name).toEqual([...flags].sort((a, b) => Number(b) - Number(a)));
      const ranks = column.filter((card) => card.expedited === false).map((card) => card.rank);
      expect(ranks, status.name).toEqual([...ranks].sort((a, b) => a - b));
      if (flags.includes(true) && flags.includes(false)) mixed += 1;
    }
    expect(mixed, 'a column in the sample mixes expedited and ordinary cards').toBeGreaterThan(0);
  });
});

describe('the lookups', () => {
  it('finds by search, with where it matched and a total before paging', async () => {
    const all = await read<{ total: number; hits: { card: IssueCard; matched: string[]; closedAt: string | null }[] }>('/api/search');
    expect(all.total).toBe(resolved.issues.length);

    const title = resolved.issues[0].title.split(' ')[0];
    const found = await read<{ total: number; hits: { card: IssueCard; matched: string[] }[] }>(`/api/search?q=${encodeURIComponent(title.toLowerCase())}`);
    expect(found.total).toBeGreaterThan(0);
    for (const hit of found.hits) expect(hit.matched.length).toBeGreaterThan(0);
    expect(found.hits.some((hit) => hit.card.key === resolved.issues[0].key && hit.matched.includes('title'))).toBe(true);

    const page = await read<{ total: number; hits: unknown[] }>('/api/search?limit=3&offset=1');
    expect(page.hits).toHaveLength(3);
    expect(page.total).toBe(resolved.issues.length);

    const done = await read<{ hits: { closedAt: string | null }[] }>('/api/search?closedFrom=2000-01-01');
    expect(done.hits.length).toBeGreaterThan(0);
    expect(done.hits.every((hit) => hit.closedAt !== null)).toBe(true);
  });

  it('reads q as words only, and refuses mode=hql', async () => {
    const title = resolved.issues[0].title.split(' ')[0];
    const found = await read<{ readAs: string | null; hqlHint: string | null }>(`/api/search?q=${encodeURIComponent(title.toLowerCase())}`);
    expect(found.readAs).toBe('text');
    expect(found.hqlHint).toBeNull();

    const blank = await read<{ readAs: string | null }>('/api/search');
    expect(blank.readAs).toBeNull();

    const res = await fetch('/api/search?mode=hql&q=type%20%3D%20epic');
    expect(res.status).toBe(400);
    expect(await res.json()).toEqual({ error: 'the demo searches by words only - HQL needs a running Hatch' });
  });

  it('goes to a key, a number or a title', async () => {
    const byKey = await read<{ rows: { key: string; number: number; outOfScope: boolean; statusName: string }[]; more: boolean }>('/api/go-to?q=cafe-1');
    expect(byKey.rows[0].key).toBe('CAFE-1');
    expect(byKey.rows.every((row) => row.outOfScope === false && row.statusName !== '')).toBe(true);
    const byNumber = await read<{ rows: { key: string }[] }>('/api/go-to?q=3');
    expect(byNumber.rows.map((row) => row.key)).toContain('CAFE-3');
    const byTitle = await read<{ rows: { key: string }[] }>(`/api/go-to?q=${encodeURIComponent(resolved.issues[2].title.toUpperCase())}`);
    expect(byTitle.rows.map((row) => row.key)).toContain(resolved.issues[2].key);
  });

  it('lists dreams, filtered and paged', async () => {
    const page = await read<{ dreams: { id: number }[]; total: number }>('/api/dreams');
    expect(page.total).toBe(resolved.dreams.length);
    const one = await read<{ dreams: { id: number }[]; total: number }>('/api/dreams?limit=1');
    expect(one.dreams).toHaveLength(1);
    expect(one.total).toBe(resolved.dreams.length);
    const none = await read<{ total: number }>('/api/dreams?q=zzzzqqqq');
    expect(none.total).toBe(0);
  });

  it('hears from the runners lately, or from all of them', async () => {
    const all = await read<{ name: string }[]>('/api/runners');
    const live = await read<{ name: string }[]>('/api/runners?live=true');
    expect(all).toHaveLength(resolved.runners.length);
    expect(live.length).toBeGreaterThan(0);
    expect(live.length).toBeLessThan(all.length);
    expect(live.map((runner) => runner.name)).not.toContain('Quark');
  });

  it('suggests a name no runner has, before any :name', async () => {
    const name = await read<string>('/api/runners/suggest-name');
    expect(typeof name).toBe('string');
    expect(resolved.runners.map((runner) => runner.name)).not.toContain(name);
    expect(await read('/api/runners/Nimbus/failures')).toEqual({ current: [], earlier: [] });
  });

  it('has nothing for attachments, and says so', async () => {
    expect(await read('/api/attachments?ids=1,2')).toEqual([]);
  });
});

describe('the parked read', () => {
  async function file(body: Record<string, unknown>): Promise<Issue> {
    const res = await fetch('/api/issues', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ projectId: 1, ...body }) });
    expect(res.status).toBe(201);
    return res.json();
  }

  /* The sample's own parked tickets: what the tests below add theirs to. */
  const SAMPLE_PARKED = ['CAFE-22', 'CAFE-23', 'CAFE-24', 'CAFE-32', 'CAFE-38', 'CAFE-41'];

  it('holds a few parked tickets, each saying why, and nothing sent apart unless asked', async () => {
    const board = await read<Board>('/api/board');
    expect(board.issues.filter((card) => card.parked != null).map((card) => card.key).sort()).toEqual(SAMPLE_PARKED);
    expect(board.issues.find((card) => card.key === 'CAFE-24')?.parked).toMatchObject({ pause: 'ancestor', from: 'CAFE-22' });
    expect(board).not.toHaveProperty('parkedCounts');
    expect(board).not.toHaveProperty('parkedCards');
  });

  it('names an own pause on the card and the issue, filed paused and so parked since it was filed', async () => {
    const paused = await file({ type: 'bug', title: 'a paused bug', priority: 'paused' });

    const [card] = await read<IssueCard[]>(`/api/board/cards?keys=${paused.key}`);
    const issue = await read<Issue>(`/api/issues/${paused.key}`);

    expect(card.parked).toEqual({ pause: 'own', from: null, since: paused.createdAt, by: null });
    expect(issue.parked).toEqual(card.parked);
  });

  it('sends parked cards apart, counted by column and project, and cut at columnCards', async () => {
    const before = await read<Board>('/api/board?parked=cards');
    const first = await file({ type: 'bug', title: 'one', priority: 'paused' });
    await file({ type: 'bug', title: 'two', priority: 'paused' });
    const inColumn = (board: Board) => board.parkedCounts?.find((entry) => entry.statusId === first.statusId)?.count ?? 0;
    const cardsInColumn = (board: Board) => (board.parkedCards ?? []).filter((card) => card.statusId === first.statusId);

    const counts = await read<Board>('/api/board?parked=counts');
    expect(counts.issues.map((card) => card.key)).not.toContain(first.key);
    expect(counts.issues.every((card) => card.parked == null)).toBe(true);
    expect(inColumn(counts)).toBe(inColumn(before) + 2);
    expect(counts).not.toHaveProperty('parkedCards');

    const cards = await read<Board>('/api/board?parked=cards');
    expect(cards.parkedCards).toHaveLength((before.parkedCards?.length ?? 0) + 2);
    expect(cardsInColumn(await read<Board>('/api/board?parked=cards&columnCards=1'))).toHaveLength(1);
    expect(cardsInColumn(await read<Board>(`/api/board?parked=cards&columnCards=1&fullColumns=${first.statusId}`))).toHaveLength(
      inColumn(counts),
    );
  });

  it('answers any other value of parked with a 400 and one sentence', async () => {
    const res = await fetch('/api/board?parked=all');
    expect(res.status).toBe(400);
    expect(await res.json()).toEqual({ error: "parked is counts or cards - not 'all'" });
  });
});

describe('what a parked ticket waits for, and where a split went', () => {
  const comment = (id: number, over: Record<string, unknown> = {}) =>
    ({ id, author: 'Nimbus', body: 'Has the payments provider approved our account?', kind: 'question', answersId: null, ...over }) as never;

  it('reads the newest question of the pausing ticket, and nothing where there is none', () => {
    const state = createDemoState(now);
    const parked = state.issues.find((issue) => issue.key === 'CAFE-24')!;
    expect(parkedOf(state, parked)).not.toHaveProperty('waitsFor');

    state.comments['CAFE-22'] = [comment(9001)];
    expect(parkedOf(state, parked)?.waitsFor).toEqual({ issueKey: 'CAFE-22', body: 'Has the payments provider approved our account?' });
  });

  it('carries the newest answer of the question it waits for, once one is given', () => {
    const state = createDemoState(now);
    const parked = state.issues.find((issue) => issue.key === 'CAFE-24')!;

    state.comments['CAFE-22'] = [comment(9001)];
    expect(parkedOf(state, parked)?.waitsFor).not.toHaveProperty('answered');

    state.comments['CAFE-22'] = [
      comment(9001),
      comment(9002, { kind: 'answer', answersId: 9001, author: 'Cel', body: 'Yes, signed off.', createdAt: '2031-03-02T00:00:00Z' }),
    ];
    expect(parkedOf(state, parked)?.waitsFor).toEqual({
      issueKey: 'CAFE-22',
      body: 'Has the payments provider approved our account?',
      answered: { at: '2031-03-02T00:00:00Z', by: 'Cel', body: 'Yes, signed off.' },
    });

    state.comments['CAFE-22'].push(
      comment(9003, { kind: 'answer', answersId: 9001, author: 'Dev', body: 'Confirmed.', createdAt: '2031-03-03T00:00:00Z' }),
    );
    expect(parkedOf(state, parked)?.waitsFor?.answered).toEqual({ at: '2031-03-03T00:00:00Z', by: 'Dev', body: 'Confirmed.' });
  });

  it('reads each split off the ticket\'s own history, and skips a whole park and a move', () => {
    const state = createDemoState(now);
    const issue = state.issues[0];
    const event = (id: number, at: string, role: string, from: string, to: string) =>
      ({ id, actor: 'Nimbus', kind: 'split_off', payload: { role, from, to }, at }) as never;
    state.events[issue.key] = [
      event(2, '2031-03-10T00:00:00Z', 'original', issue.key, 'CAFE-90'),
      event(3, '2031-03-11T00:00:00Z', 'original', issue.key, issue.key),
      event(4, '2031-03-12T00:00:00Z', 'moved', 'CAFE-5', 'CAFE-91'),
      event(1, '2031-03-01T00:00:00Z', 'new', 'CAFE-80', issue.key),
    ];

    expect(splitLineageOf(state, issue)).toEqual([
      { kind: 'from', at: '2031-03-01T00:00:00Z', otherKey: 'CAFE-80' },
      { kind: 'to', at: '2031-03-10T00:00:00Z', otherKey: 'CAFE-90' },
    ]);
  });

  it('answers an empty list for an issue that was never split, as the sample has none', async () => {
    const issue = await read<Issue>('/api/issues/CAFE-1');
    expect(issue.splitLineage).toEqual([]);
  });
});
