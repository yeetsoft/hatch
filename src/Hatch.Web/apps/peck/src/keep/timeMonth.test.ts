import { describe, expect, it, vi } from 'vitest';
import { createApi } from './api';
import { createReadSessions } from './timeMonth';
import { aSignInPage, hatchSays } from './testKit';

const query = { from: '2026-11-01', to: '2026-11-30', offsetMinutes: 60 };

function setup(answer: () => Response | Promise<Response>, online = true) {
  const fetch = vi.fn(async (_input: RequestInfo | URL) => answer());
  return { read: createReadSessions({ api: createApi(fetch), isOnline: () => online }), fetch };
}

const wire = (overrides: Record<string, unknown> = {}) => ({
  id: 's1',
  startedAt: '2026-11-30T09:00:00Z',
  endedAt: '2026-11-30T11:30:00Z',
  purpose: null,
  entries: [],
  ...overrides,
});

describe('readSessions', () => {
  it('asks for the days and the offset', async () => {
    const { read, fetch } = setup(() => hatchSays(200, { sessions: [] }));

    expect(await read(query)).toEqual({ kind: 'ok', sessions: [] });
    expect(String(fetch.mock.calls[0][0])).toBe('/api/me/work-sessions?from=2026-11-01&to=2026-11-30&offsetMinutes=60');
  });

  it('reads each session’s times, purpose and notes, a running one with no end', async () => {
    const { read } = setup(() =>
      hatchSays(200, {
        sessions: [
          wire({ id: 'run', endedAt: null }),
          wire({
            purpose: 'Invoices',
            entries: [
              { id: 'n2', kind: 'note', at: '2026-11-30T10:00:00Z', text: 'later' },
              { id: 'n1', kind: 'note', at: '2026-11-30T09:30:00Z', text: 'earlier' },
              { id: 'x', kind: 'todo_made', at: '2026-11-30T09:40:00Z', text: null },
            ],
          }),
        ],
      }),
    );

    const answer = await read(query);

    expect(answer).toEqual({
      kind: 'ok',
      sessions: [
        { id: 'run', startedAt: Date.parse('2026-11-30T09:00:00Z'), endedAt: null, purpose: null, notes: [] },
        {
          id: 's1',
          startedAt: Date.parse('2026-11-30T09:00:00Z'),
          endedAt: Date.parse('2026-11-30T11:30:00Z'),
          purpose: 'Invoices',
          notes: [
            { id: 'n1', at: Date.parse('2026-11-30T09:30:00Z'), text: 'earlier' },
            { id: 'n2', at: Date.parse('2026-11-30T10:00:00Z'), text: 'later' },
          ],
        },
      ],
    });
  });

  it('takes an answer with no purpose for none, and refuses one whose parts are wrong', async () => {
    const { purpose: _purpose, ...none } = wire();
    expect(await setup(() => hatchSays(200, { sessions: [none] })).read(query)).toMatchObject({ kind: 'ok' });

    for (const bad of [wire({ id: 4 }), wire({ startedAt: 'soon' }), wire({ endedAt: 'later' }), wire({ purpose: 3 }), wire({ entries: 'none' }), 'a session']) {
      expect(await setup(() => hatchSays(200, { sessions: [bad] })).read(query)).toEqual({ kind: 'failed' });
    }
    expect(await setup(() => hatchSays(200, {})).read(query)).toEqual({ kind: 'failed' });
  });

  it('is no signal offline, with nothing fetched', async () => {
    const { read, fetch } = setup(() => hatchSays(200, { sessions: [] }), false);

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
