import { vi } from 'vitest';
import type { ChangeResult, HeldField } from './changes';
import type { Session } from './signOut';
import type { HeardName, ListFull, ListSummary, TodoFull } from './types';

/** What the tests of `keep/` share: a Hatch that answers the way its routes do. Never bundled. */

/** A `Session` backed by a plain variable, standing in for one browser's `localStorage`. */
export function fakeSession(): Session {
  let stored: string | null = null;
  return {
    read: () => stored,
    write: (value) => (stored = value),
    clear: () => (stored = null),
  };
}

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
  tickets: [{ key: 'HA-1', title: 'A ticket', column: 'To Do', landed: false, waits: false, place: 2, places: 8 }],
  countedSeconds: 0,
  countedByPerson: [],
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

/** One entry of a session, as Hatch writes it: a note, with the time it was made at in UTC. */
export type WireEntry = { id: string; kind: string; at: string; text: string };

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
type ScriptedResult = { outcome: string; key?: string; reason?: string; held?: HeldField[] };

export function createHatch() {
  const state = {
    lists: [] as ListSummary[],
    fulls: new Map<string, ListFull>(),
    /** What `/heard` answers for a list; a list with none answers `404`, as an older Hatch does. */
    heards: new Map<string, HeardName[]>(),
    me: { kind: 'person', name: 'Mary' } as unknown,
    /** The session running in Hatch, or null; every route of `/api/me/work-sessions` reads and moves it. */
    running: null as { id: string; startedAt: string; endedAt: null; entries: WireEntry[] } | null,
    /** The session the last clock-out ended. */
    ended: null as { id: string; startedAt: string; endedAt: string; entries: WireEntry[] } | null,
    /** What `/api/projects` answers; undefined answers `404`, as a Hatch with no such route does. */
    projects: undefined as unknown,
    broken: new Map<string, Answer>(),
    /** An answer for one call, named `METHOD /path`, as the routes that make a list or change its people are steered. */
    answers: new Map<string, Answer>(),
  };
  const calls: { path: string; mark: string | null }[] = [];
  /** The bodies of the work session calls, as sent. */
  const worked: { method: string; path: string; body: unknown }[] = [];

  const changeState = {
    posts: [] as unknown[][],
    written: new Map<string, string>(),
    script: new Map<string, ScriptedResult>(),
    omit: new Set<string>(),
    malformed: new Map<string, string | undefined>(),
    dropNext: false,
  };

  function resultFor(sent: { id: string; kind?: string; todo?: string }): ChangeResult {
    const id = sent.id;
    const lower = id.toLowerCase();

    const scripted = changeState.script.get(lower);
    if (scripted) {
      if (scripted.outcome === 'written' || scripted.outcome === 'already_written') changeState.written.set(lower, scripted.key ?? id);
      return { id, ...scripted };
    }

    const already = changeState.written.get(lower);
    if (already !== undefined) return { id, outcome: 'already_written', key: already };

    const key = sent.kind === 'make' ? `K${changeState.written.size + 1}` : (sent.todo ?? id);
    changeState.written.set(lower, key);
    return { id, outcome: 'written', key };
  }

  async function postChanges(init: RequestInit | undefined): Promise<Response> {
    const sent = (JSON.parse(String(init?.body)) as { changes: { id: string; kind?: string; todo?: string }[] }).changes;
    changeState.posts.push(sent);

    const malformed = sent.find((one) => changeState.malformed.has(one.id.toLowerCase()));
    if (malformed) {
      const sentence = changeState.malformed.get(malformed.id.toLowerCase());
      return sentence === undefined ? hatchSays(400) : hatchSays(400, sentence);
    }

    const drop = changeState.dropNext;
    changeState.dropNext = false;

    const results = sent.map(resultFor).filter((result) => !changeState.omit.has(result.id.toLowerCase()));

    if (drop) throw new TypeError('Failed to fetch');
    return hatchSays(200, { results });
  }

  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const path = String(input);
    const sent = new Headers(init?.headers).get('If-None-Match');
    calls.push({ path, mark: sent === null ? null : sent.replaceAll('"', '') });

    const scripted = state.answers.get(`${init?.method ?? 'GET'} ${path}`);
    if (scripted) return scripted();

    const broken = state.broken.get(path);
    if (broken) return broken();

    if (path === '/api/todos/changes' && init?.method === 'POST') return postChanges(init);
    if (path === '/api/auth/sign-out' && init?.method === 'POST') return hatchSays(204);

    if (path.startsWith('/api/me/work-sessions/')) {
      const method = init?.method ?? 'GET';
      const body = init?.body === undefined ? {} : (JSON.parse(String(init.body)) as { startedAt?: string; endedAt?: string });
      worked.push({ method, path, body });
      if (method === 'GET' && path === '/api/me/work-sessions/running') return hatchSays(200, { session: state.running });
      if (method === 'POST' && path === '/api/me/work-sessions/clock-in') {
        state.running ??= { id: 'ws-1', startedAt: body.startedAt ?? new Date().toISOString(), endedAt: null, entries: [] };
        return hatchSays(200, { session: state.running });
      }
      if (method === 'POST' && path === '/api/me/work-sessions/clock-out') {
        if (!state.running) return hatchSays(409, 'You are not clocked in.');
        state.ended = { id: state.running.id, startedAt: state.running.startedAt, endedAt: body.endedAt ?? new Date().toISOString(), entries: state.running.entries };
        state.running = null;
        return hatchSays(200, { session: state.ended });
      }
      const entries = /^\/api\/me\/work-sessions\/([^/]+)\/entries$/.exec(path);
      if (method === 'POST' && entries) {
        const sent = JSON.parse(String(init?.body)) as { id: string; text: string };
        if (state.running?.id !== entries[1]) return hatchSays(state.ended?.id === entries[1] ? 409 : 404, state.ended?.id === entries[1] ? 'That session has ended.' : undefined);
        // The same id again answers the note already written, as Hatch does, and writes no second.
        const written = state.running.entries.find((entry) => entry.id === sent.id);
        if (written) return hatchSays(200, { entry: written });
        const entry: WireEntry = { id: sent.id, kind: 'note', at: new Date().toISOString(), text: sent.text.trim() };
        state.running.entries.push(entry);
        return hatchSays(200, { entry });
      }
      if (method === 'PATCH') {
        const id = path.slice('/api/me/work-sessions/'.length);
        if (state.running?.id === id) {
          state.running = { ...state.running, startedAt: body.startedAt ?? state.running.startedAt };
          return hatchSays(200, { session: state.running });
        }
        if (state.ended?.id === id) {
          state.ended = { ...state.ended, endedAt: body.endedAt ?? state.ended.endedAt };
          return hatchSays(200, { session: state.ended });
        }
      }
      return hatchSays(404);
    }

    if (path === '/api/me') return hatchSays(200, state.me);
    if (path === '/api/projects') return state.projects === undefined ? hatchSays(404) : hatchSays(200, state.projects);
    if (path === '/api/lists') return hatchSays(200, state.lists);

    const heardOf = /^\/api\/lists\/([^/]+)\/heard$/.exec(path);
    if (heardOf) {
      const names = state.heards.get(heardOf[1]);
      return names ? hatchSays(200, names) : hatchSays(404);
    }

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

  /** What `POST /api/todos/changes` has seen and how it answers, for a test to steer or read. */
  const changes = {
    /** Every batch posted, in the bodies sent. */
    posts: changeState.posts,
    /** The key a change id was written under, once seen. */
    written: (id: string) => changeState.written.get(id.toLowerCase()),
    /** The next time this id is seen, answer it this way instead of the default `written`. */
    answer: (id: string, result: ScriptedResult) => void changeState.script.set(id.toLowerCase(), result),
    /** The result for this id never comes back, as if the answer did not name it. */
    omit: (id: string) => void changeState.omit.add(id.toLowerCase()),
    /** Stops omitting this id's result. */
    allow: (id: string) => void changeState.omit.delete(id.toLowerCase()),
    /** A batch naming this id is refused whole, `400`, with `sentence` or none. */
    malformed: (id: string, sentence?: string) => void changeState.malformed.set(id.toLowerCase(), sentence),
    /** The next post's answer is lost, as a cut signal loses it, though the write it describes still lands. */
    dropNext: () => void (changeState.dropNext = true),
  };

  return { state, fetch, calls, callsTo, worked, hold, drop, changes };
}
