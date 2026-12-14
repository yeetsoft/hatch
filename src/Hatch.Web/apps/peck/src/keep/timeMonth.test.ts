import { describe, expect, it, vi } from 'vitest';
import { createApi } from './api';
import { createReadSessions, createSetRounding } from './timeMonth';
import { aSignInPage, hatchSays } from './testKit';

const query = { from: '2026-11-01', to: '2026-11-30', offsetMinutes: 60 };

function setup(answer: () => Response | Promise<Response>, online = true) {
  const fetch = vi.fn(async (_input: RequestInfo | URL) => answer());
  return { read: createReadSessions({ api: createApi(fetch), isOnline: () => online }), fetch };
}

function setupRounding(answer: () => Response | Promise<Response>, online = true) {
  const fetch = vi.fn(async (_input: RequestInfo | URL, _init?: RequestInit) => answer());
  return { setRounding: createSetRounding({ api: createApi(fetch), isOnline: () => online }), fetch };
}

const wire = (overrides: Record<string, unknown> = {}) => ({
  id: 's1',
  startedAt: '2026-11-30T09:00:00Z',
  endedAt: '2026-11-30T11:30:00Z',
  purpose: null,
  entries: [],
  seconds: 9000,
  hours: 2.5,
  focus: null,
  ...overrides,
});

describe('tickets of a session', () => {
  const read = async (tickets: unknown) => {
    const { read: readSessions } = setup(() => hatchSays(200, { rounding: 'none', sessions: [wire(tickets === undefined ? {} : { tickets })] }));
    const answer = await readSessions(query);
    return answer.kind === 'ok' ? answer.sessions[0].tickets : answer;
  };

  it('reads each ticket in the order Hatch gave them', async () => {
    expect(
      await read([
        { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false },
        { key: 'HA-9', title: 'Hang the sign', type: 'Story', column: 'Done', landed: true },
      ]),
    ).toEqual([
      { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false },
      { key: 'HA-9', title: 'Hang the sign', type: 'Story', column: 'Done', landed: true },
    ]);
  });

  it('reads a ticket the person may not see as an entry with an empty key', async () => {
    expect(await read([{ key: '', title: '', type: '', column: '', landed: false }])).toEqual([{ key: '', title: '', type: '', column: '', landed: false }]);
  });

  it('reads none where there is no list, or the list is not a list', async () => {
    expect(await read(undefined)).toEqual([]);
    expect(await read(null)).toEqual([]);
    expect(await read('HA-1')).toEqual([]);
    expect(await read({ key: 'HA-1' })).toEqual([]);
  });

  it('skips an element that is not a ticket, and keeps the rest', async () => {
    expect(
      await read([
        null,
        'HA-1',
        { key: 5, title: '', type: '', column: '', landed: false },
        { key: 'HA-2', title: 'No type', column: '', landed: false },
        { key: 'HA-3', title: 'Whole', type: 'Task', column: 'To Do', landed: 'yes' },
      ]),
    ).toEqual([{ key: 'HA-3', title: 'Whole', type: 'Task', column: 'To Do', landed: false }]);
  });
});

describe('readSessions', () => {
  const linesOf = async (entries: unknown[]) => {
    const { read } = setup(() => hatchSays(200, { rounding: 'none', sessions: [wire({ entries })] }));
    const answer = await read(query);
    return answer.kind === 'ok' ? answer.sessions[0].lines : null;
  };

  it('reads a todo line of either kind, and a todo it cannot read as one the person cannot see', async () => {
    const at = '2026-11-30T09:40:00Z';
    const lines = await linesOf([
      { id: 'a', kind: 'todo_made', at, text: null, todo: { key: 'K-1', title: 'T', listKey: 'K', listName: 'List' } },
      { id: 'b', kind: 'todo_done', at, text: null, todo: { key: 'K-2', title: 'U', listKey: 'K' } },
      { id: 'c', kind: 'todo_done', at, text: null, todo: 'K-2' },
      { id: 'd', kind: 'todo_made', at, text: null },
    ]);

    expect(lines).toEqual([
      { id: 'a', kind: 'todo_made', at: Date.parse(at), todo: { key: 'K-1', title: 'T', listKey: 'K', listName: 'List' } },
      { id: 'b', kind: 'todo_done', at: Date.parse(at), todo: null },
      { id: 'c', kind: 'todo_done', at: Date.parse(at), todo: null },
      { id: 'd', kind: 'todo_made', at: Date.parse(at), todo: null },
    ]);
  });

  it('drops a line with no id, no readable time or another kind, and keeps notes out of the lines', async () => {
    const at = '2026-11-30T09:40:00Z';
    const lines = await linesOf([
      { kind: 'todo_made', at, todo: null },
      { id: 5, kind: 'todo_made', at, todo: null },
      { id: 'b', kind: 'todo_made', at: 'not a time', todo: null },
      { id: 'c', kind: 'todo_made', todo: null },
      { id: 'd', kind: 'note', at, text: 'a note' },
      { id: 'e', kind: 'unknown', at, todo: null },
      null,
      'text',
    ]);

    expect(lines).toEqual([]);
  });

  it('asks for the days and the offset', async () => {
    const { read, fetch } = setup(() => hatchSays(200, { sessions: [], rounding: 'none' }));

    expect(await read(query)).toEqual({ kind: 'ok', sessions: [], rounding: 'none' });
    expect(String(fetch.mock.calls[0][0])).toBe('/api/me/work-sessions?from=2026-11-01&to=2026-11-30&offsetMinutes=60');
  });

  it('reads each session’s times, purpose, notes, seconds and hours, a running one with no end and none of either', async () => {
    const { read } = setup(() =>
      hatchSays(200, {
        rounding: 'quarter',
        sessions: [
          wire({ id: 'run', endedAt: null, seconds: null, hours: null }),
          wire({
            purpose: 'Invoices',
            entries: [
              { id: 'n2', kind: 'note', at: '2026-11-30T10:00:00Z', text: 'later' },
              { id: 'n1', kind: 'note', at: '2026-11-30T09:30:00Z', text: 'earlier' },
              { id: 'x', kind: 'todo_made', at: '2026-11-30T09:40:00Z', text: null, todo: { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' } },
              { id: 'y', kind: 'todo_done', at: '2026-11-30T09:35:00Z', text: null, todo: null },
              { id: 'z', kind: 'clock_in', at: '2026-11-30T09:00:00Z', text: null, todo: null },
            ],
          }),
        ],
      }),
    );

    const answer = await read(query);

    expect(answer).toEqual({
      kind: 'ok',
      rounding: 'quarter',
      sessions: [
        { id: 'run', startedAt: Date.parse('2026-11-30T09:00:00Z'), endedAt: null, purpose: null, notes: [], tickets: [], lines: [], seconds: null, hours: null, focus: null },
        {
          id: 's1',
          startedAt: Date.parse('2026-11-30T09:00:00Z'),
          endedAt: Date.parse('2026-11-30T11:30:00Z'),
          purpose: 'Invoices',
          notes: [
            { id: 'n1', at: Date.parse('2026-11-30T09:30:00Z'), text: 'earlier' },
            { id: 'n2', at: Date.parse('2026-11-30T10:00:00Z'), text: 'later' },
          ],
          tickets: [],
          lines: [
            { id: 'y', kind: 'todo_done', at: Date.parse('2026-11-30T09:35:00Z'), todo: null },
            { id: 'x', kind: 'todo_made', at: Date.parse('2026-11-30T09:40:00Z'), todo: { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' } },
          ],
          seconds: 9000,
          hours: 2.5,
          focus: null,
        },
      ],
    });
  });

  it('reads a session’s Focus time, and the todos it names, most seconds first, the hidden row and all', async () => {
    const { read } = setup(() =>
      hatchSays(200, {
        rounding: 'none',
        sessions: [
          wire({
            focus: {
              seconds: 1200,
              todos: [
                { seconds: 900, todo: { key: 'TODO-2', title: 'Mop the floor', listKey: 'TODO', listName: 'Todos' } },
                { seconds: 300, todo: null },
              ],
            },
          }),
        ],
      }),
    );

    const answer = await read(query);

    expect(answer).toMatchObject({
      kind: 'ok',
      sessions: [
        {
          focus: {
            seconds: 1200,
            todos: [
              { seconds: 900, todo: { key: 'TODO-2', title: 'Mop the floor', listKey: 'TODO', listName: 'Todos' } },
              { seconds: 300, todo: null },
            ],
          },
        },
      ],
    });
  });

  it('refuses a session whose Focus is not null, nor seconds and todos, nor a todo with every field a string', async () => {
    for (const focus of [
      'none',
      { seconds: 'none', todos: [] },
      { seconds: 1, todos: 'none' },
      { seconds: 1, todos: [{ seconds: 'none', todo: null }] },
      { seconds: 1, todos: [{ seconds: 1, todo: { key: 'TODO-1', title: 'T', listKey: 'TODO' } }] },
    ]) {
      expect(await setup(() => hatchSays(200, { sessions: [wire({ focus })], rounding: 'none' })).read(query)).toEqual({ kind: 'failed' });
    }
  });

  it('takes an answer with no purpose for none, and refuses one whose parts are wrong', async () => {
    const { purpose: _purpose, ...none } = wire();
    expect(await setup(() => hatchSays(200, { sessions: [none], rounding: 'none' })).read(query)).toMatchObject({ kind: 'ok' });

    for (const bad of [
      wire({ id: 4 }),
      wire({ startedAt: 'soon' }),
      wire({ endedAt: 'later' }),
      wire({ purpose: 3 }),
      wire({ entries: 'none' }),
      wire({ seconds: 'none' }),
      wire({ hours: 'none' }),
      'a session',
    ]) {
      expect(await setup(() => hatchSays(200, { sessions: [bad], rounding: 'none' })).read(query)).toEqual({ kind: 'failed' });
    }
    expect(await setup(() => hatchSays(200, {})).read(query)).toEqual({ kind: 'failed' });
  });

  it('refuses a session with no seconds or hours at all: Hatch must carry them, even null', async () => {
    const { seconds: _seconds, ...noSeconds } = wire();
    const { hours: _hours, ...noHours } = wire();
    expect(await setup(() => hatchSays(200, { sessions: [noSeconds], rounding: 'none' })).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, { sessions: [noHours], rounding: 'none' })).read(query)).toEqual({ kind: 'failed' });
  });

  it('refuses an answer with no rounding, or one not none, quarter or half', async () => {
    expect(await setup(() => hatchSays(200, { sessions: [] })).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, { sessions: [], rounding: 'daily' })).read(query)).toEqual({ kind: 'failed' });
  });

  it('is no signal offline, with nothing fetched', async () => {
    const { read, fetch } = setup(() => hatchSays(200, { sessions: [], rounding: 'none' }), false);

    expect(await read(query)).toEqual({ kind: 'no-signal' });
    expect(fetch).not.toHaveBeenCalled();
  });

  it('is no signal behind a Wi-Fi sign-in page, or with Hatch out of reach', async () => {
    expect(await setup(aSignInPage).read(query)).toEqual({ kind: 'no-signal' });
    expect(await setup(() => Promise.reject(new TypeError('Failed to fetch'))).read(query)).toEqual({ kind: 'no-signal' });
  });

  it('tells a sign-in that ran out from Hatch failing, or refusing the days', async () => {
    expect(await setup(() => hatchSays(401)).read(query)).toEqual({ kind: 'signed-out' });
    expect(await setup(() => hatchSays(500)).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(400, 'the last day is before the first')).read(query)).toEqual({ kind: 'failed' });
  });
});

describe('setRounding', () => {
  it('sends the step chosen, and answers ok', async () => {
    const { setRounding, fetch } = setupRounding(() => hatchSays(200, { step: 'quarter' }));

    expect(await setRounding('quarter')).toEqual({ kind: 'ok' });
    expect(fetch.mock.calls[0][0]).toBe('/api/me/work-sessions/rounding');
    expect(fetch.mock.calls[0][1]).toMatchObject({ method: 'PUT', body: JSON.stringify({ step: 'quarter' }) });
  });

  it('is needs-signal offline, or with Hatch out of reach, and sends nothing', async () => {
    const { setRounding, fetch } = setupRounding(() => hatchSays(200, { step: 'none' }), false);
    expect(await setRounding('none')).toEqual({ kind: 'needs-signal' });
    expect(fetch).not.toHaveBeenCalled();

    expect(await setupRounding(() => Promise.reject(new TypeError('Failed to fetch'))).setRounding('none')).toEqual({ kind: 'needs-signal' });
  });

  it('is signed-out on a 401', async () => {
    expect(await setupRounding(() => hatchSays(401)).setRounding('half')).toEqual({ kind: 'signed-out' });
  });

  it('is refused with Hatch’s own sentence on a 400', async () => {
    expect(await setupRounding(() => hatchSays(400, 'the rounding is set with step')).setRounding('half')).toEqual({
      kind: 'refused',
      sentence: 'the rounding is set with step',
    });
  });

  it('is failed on a 500, or an answer whose step does not match what was sent', async () => {
    expect(await setupRounding(() => hatchSays(500)).setRounding('half')).toEqual({ kind: 'failed' });
    expect(await setupRounding(() => hatchSays(200, { step: 'none' })).setRounding('half')).toEqual({ kind: 'failed' });
  });
});
