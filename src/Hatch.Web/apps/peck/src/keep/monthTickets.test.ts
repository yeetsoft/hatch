import { describe, expect, it, vi } from 'vitest';
import { createApi } from './api';
import { createReadMonthTickets } from './monthTickets';
import { aSignInPage, hatchSays } from './testKit';

const query = { month: '2026-11', offsetMinutes: 60 };

function setup(answer: () => Response | Promise<Response>, online = true) {
  const fetch = vi.fn(async (_input: RequestInfo | URL) => answer());
  return { read: createReadMonthTickets({ api: createApi(fetch), isOnline: () => online }), fetch };
}

const ticket = (overrides: Record<string, unknown> = {}) => ({
  key: 'HA-12',
  title: 'Fix the door',
  type: 'Task',
  column: 'In Progress',
  landed: false,
  days: ['2026-11-03', '2026-11-05'],
  ...overrides,
});

describe('readMonthTickets', () => {
  it('asks for the month at the offset, and reads each ticket in the order Hatch gave them', async () => {
    const { read, fetch } = setup(() => hatchSays(200, { month: '2026-11', hidden: 2, tickets: [ticket(), ticket({ key: 'HA-9', title: 'Hang the sign', column: 'Done', landed: true, days: ['2026-11-04'] })] }));

    expect(await read(query)).toEqual({
      kind: 'ok',
      hidden: 2,
      tickets: [
        { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false, days: ['2026-11-03', '2026-11-05'] },
        { key: 'HA-9', title: 'Hang the sign', type: 'Task', column: 'Done', landed: true, days: ['2026-11-04'] },
      ],
    });
    expect(String(fetch.mock.calls[0][0])).toBe('/api/me/work-sessions/tickets?month=2026-11&offsetMinutes=60');
  });

  it('reads a month that named none', async () => {
    const { read } = setup(() => hatchSays(200, { month: '2026-11', hidden: 0, tickets: [] }));

    expect(await read(query)).toEqual({ kind: 'ok', tickets: [], hidden: 0 });
  });

  it('drops an element that is not a ticket, and keeps the rest', async () => {
    const { read } = setup(() => hatchSays(200, { hidden: 0, tickets: [null, 'HA-1', ticket({ key: 5 }), ticket({ title: undefined }), ticket({ key: 'HA-3', landed: 'yes' })] }));

    expect(await read(query)).toEqual({ kind: 'ok', hidden: 0, tickets: [{ key: 'HA-3', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false, days: ['2026-11-03', '2026-11-05'] }] });
  });

  it('fails where a ticket has days that are not a list of strings', async () => {
    for (const days of [undefined, null, '2026-11-03', [3], ['2026-11-03', null]]) {
      const { read } = setup(() => hatchSays(200, { hidden: 0, tickets: [ticket({ days })] }));

      expect(await read(query)).toEqual({ kind: 'failed' });
    }
  });

  it('fails where the answer has no list of tickets, or no count hidden', async () => {
    expect(await setup(() => hatchSays(200, { hidden: 0 })).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, { tickets: [] })).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, { tickets: [], hidden: -1 })).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(200, { tickets: [], hidden: '1' })).read(query)).toEqual({ kind: 'failed' });
  });

  it('answers no-signal, and makes no call, where the browser is offline', async () => {
    const { read, fetch } = setup(() => hatchSays(200, { tickets: [], hidden: 0 }), false);

    expect(await read(query)).toEqual({ kind: 'no-signal' });
    expect(fetch).not.toHaveBeenCalled();
  });

  it('answers no-signal where Hatch cannot be reached', async () => {
    const { read } = setup(() => Promise.reject(new TypeError('Failed to fetch')));

    expect(await read(query)).toEqual({ kind: 'no-signal' });
  });

  it('answers no-signal for a sign-in page, as the sessions read does, and signed-out for a 401', async () => {
    expect(await setup(() => hatchSays(401)).read(query)).toEqual({ kind: 'signed-out' });
    expect(await setup(aSignInPage).read(query)).toEqual({ kind: 'no-signal' });
  });

  it('answers failed for any other answer', async () => {
    expect(await setup(() => hatchSays(500)).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(400, 'A month is YYYY-MM.')).read(query)).toEqual({ kind: 'failed' });
    expect(await setup(() => hatchSays(403)).read(query)).toEqual({ kind: 'failed' });
  });
});
