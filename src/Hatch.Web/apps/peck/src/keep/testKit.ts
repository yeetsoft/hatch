import { vi } from 'vitest';
import type { ListFull, ListSummary, TodoFull } from './types';

/** What the tests of `keep/` share: a Hatch that answers the way its routes do. Never bundled. */

export const summary = (key: string, myRole = 'owner'): ListSummary => ({
  key,
  name: `List ${key}`,
  createdAt: '2026-12-01T09:00:00+00:00',
  members: [{ personId: 'p1', name: 'Mary', role: myRole }],
  myRole,
});

export const todo = (key: string, title: string, state: TodoFull['state'] = 'open'): TodoFull => ({
  key,
  title,
  state,
  inInbox: false,
  askedBy: { name: 'Theo', personId: null },
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00+00:00',
  closedAt: null,
  linkedTicket: { key: 'HA-1', title: 'A ticket', column: 'To Do' },
  comments: [{ id: 1, author: 'Mary', body: 'a comment', kind: 'comment', createdAt: '2026-12-01T09:30:00+00:00' }],
  events: [{ id: 1, actor: 'Mary', kind: 'created', payload: null, at: '2026-12-01T09:00:00+00:00' }],
});

export const full = (key: string, mark: string, titles: string[] = ['First']): ListFull => ({
  key,
  name: `List ${key}`,
  members: [{ personId: 'p1', name: 'Mary', role: 'owner' }],
  todayAfterKey: null,
  open: titles.map((title, index) => todo(`${key}-${index + 1}`, title)),
  closed: [todo(`${key}-99`, 'Done long ago', 'done')],
  askedByNames: ['Theo'],
  mark,
  asOf: '2026-12-05T12:00:00+00:00',
});

type Answer = () => Response | Promise<Response>;

/** Hatch's own answer carries `Hatch-Revision`; a Wi-Fi sign-in page does not. */
export const hatchSays = (status: number, body?: unknown): Response =>
  new Response(body === undefined || status === 304 ? null : JSON.stringify(body), {
    status,
    headers: { 'Hatch-Revision': 'test', ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
  });

export const aSignInPage = (): Response => new Response('<!doctype html>', { status: 200 });

/**
 * A Hatch with lists in it. `lists` and `fulls` are what it holds; a route in
 * `broken` answers that instead, whatever it holds. A `/full` whose mark is the
 * one sent answers `304`, as the real one does.
 */
export function createHatch() {
  const state = {
    lists: [] as ListSummary[],
    fulls: new Map<string, ListFull>(),
    me: { kind: 'person', name: 'Mary' } as unknown,
    broken: new Map<string, Answer>(),
  };
  const calls: { path: string; mark: string | null }[] = [];

  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const path = String(input);
    const sent = new Headers(init?.headers).get('If-None-Match');
    calls.push({ path, mark: sent === null ? null : sent.replaceAll('"', '') });

    const broken = state.broken.get(path);
    if (broken) return broken();

    if (path === '/api/me') return hatchSays(200, state.me);
    if (path === '/api/lists') return hatchSays(200, state.lists);

    const match = /^\/api\/lists\/([^/]+)\/full$/.exec(path);
    const held = match && state.fulls.get(match[1]);
    if (!held) return hatchSays(404);
    return sent === `"${held.mark}"` ? hatchSays(304) : hatchSays(200, held);
  });

  /** Puts a list in Hatch, with its whole answer. */
  const hold = (key: string, mark: string, titles?: string[], role = 'owner') => {
    state.lists = [...state.lists.filter((list) => list.key !== key), summary(key, role)].sort((a, b) => (a.key < b.key ? -1 : 1));
    state.fulls.set(key, full(key, mark, titles));
  };

  /** Takes a list out of Hatch, as leaving it or deleting it does. */
  const drop = (key: string) => {
    state.lists = state.lists.filter((list) => list.key !== key);
    state.fulls.delete(key);
  };

  const callsTo = (path: string) => calls.filter((call) => call.path === path);

  return { state, fetch, calls, callsTo, hold, drop };
}
