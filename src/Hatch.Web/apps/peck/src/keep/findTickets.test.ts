import { describe, expect, it, vi } from 'vitest';
import { createApi } from './api';
import { createFindTickets } from './findTickets';
import { aSignInPage, hatchSays } from './testKit';

const statuses = [
  { id: 1, name: 'To Do', isTerminal: false, isDeferred: false },
  { id: 2, name: 'In Progress', isTerminal: false, isDeferred: false },
  { id: 3, name: 'Done', isTerminal: true, isDeferred: false },
  { id: 4, name: 'Backlog', isTerminal: false, isDeferred: true },
];

const row = (key: string, title: string, statusId: number, statusName: string, extra: object = {}) => ({
  key,
  projectKey: key.split('-')[0],
  number: Number(key.split('-')[1]),
  type: 'task',
  title,
  outOfScope: false,
  statusId,
  statusName,
  statusColor: '#000',
  ...extra,
});

function setup(rows: unknown[], options: { online?: boolean } = {}) {
  const seen: string[] = [];
  const fetch = vi.fn(async (input: RequestInfo | URL): Promise<Response> => {
    const path = String(input);
    seen.push(path);
    if (path.startsWith('/api/go-to')) return hatchSays(200, { rows, more: false });
    if (path === '/api/statuses') return hatchSays(200, statuses);
    return hatchSays(404);
  });
  const find = createFindTickets({ api: createApi(fetch), isOnline: () => options.online ?? true });
  return { find, fetch, seen };
}

describe('findTickets', () => {
  it('lists key, title and column, leaving out what has landed, been deferred or is out of scope', async () => {
    const { find } = setup([
      row('HA-1', 'Mend the gate', 1, 'To Do'),
      row('HA-2', 'Paint the shed', 3, 'Done'),
      row('HA-3', 'Someday', 4, 'Backlog'),
      row('HA-4', 'Not yours', 1, 'To Do', { outOfScope: true }),
      row('HA-5', 'Oil the hinge', 2, 'In Progress'),
    ]);

    expect(await find('gate')).toEqual({
      kind: 'ok',
      tickets: [
        { key: 'HA-1', title: 'Mend the gate', column: 'To Do' },
        { key: 'HA-5', title: 'Oil the hinge', column: 'In Progress' },
      ],
    });
  });

  it('encodes what was typed and asks for twenty', async () => {
    const { find, seen } = setup([]);

    await find('  mend & gate ');

    expect(seen[0]).toBe('/api/go-to?q=mend%20%26%20gate&limit=20');
  });

  it('reads the columns once, not again while every column it sees is one it has read', async () => {
    const { find, seen } = setup([row('HA-1', 'Mend', 1, 'To Do')]);

    await find('one');
    await find('two');

    expect(seen.filter((path) => path === '/api/statuses')).toHaveLength(1);
  });

  it('reads the columns again for a column it has not read, and offers the ticket if it is still unnamed', async () => {
    const { find, seen } = setup([row('HA-1', 'Mend', 9, 'Review')]);

    expect(await find('one')).toEqual({ kind: 'ok', tickets: [{ key: 'HA-1', title: 'Mend', column: 'Review' }] });
    await find('two');

    expect(seen.filter((path) => path === '/api/statuses')).toHaveLength(2);
  });

  it('knows a column that landed after the first read, once it reads again', async () => {
    let known = statuses.slice(0, 2);
    const fetch = vi.fn(async (input: RequestInfo | URL): Promise<Response> => {
      if (String(input) === '/api/statuses') return hatchSays(200, known);
      return hatchSays(200, { rows: [row('HA-1', 'Mend', 1, 'To Do'), row('HA-9', 'Shipped', 3, 'Done')], more: false });
    });
    const find = createFindTickets({ api: createApi(fetch), isOnline: () => true });

    expect(await find('x')).toMatchObject({ tickets: [{ key: 'HA-1' }, { key: 'HA-9' }] });
    known = statuses;
    expect(await find('x')).toEqual({ kind: 'ok', tickets: [{ key: 'HA-1', title: 'Mend', column: 'To Do' }] });
  });

  it('finds nothing for nothing typed, and asks nobody', async () => {
    const { find, fetch } = setup([]);

    expect(await find('   ')).toEqual({ kind: 'ok', tickets: [] });
    expect(fetch).not.toHaveBeenCalled();
  });

  it('is no signal when the browser is offline, with nothing fetched', async () => {
    const { find, fetch } = setup([], { online: false });

    expect(await find('gate')).toEqual({ kind: 'no-signal' });
    expect(fetch).not.toHaveBeenCalled();
  });

  it('is no signal when Hatch cannot be reached, as behind a Wi-Fi sign-in page', async () => {
    const fetch = vi.fn(async () => aSignInPage());
    const find = createFindTickets({ api: createApi(fetch), isOnline: () => true });

    expect(await find('gate')).toEqual({ kind: 'no-signal' });
  });

  it('is no signal when the columns cannot be reached after the tickets were', async () => {
    const fetch = vi.fn(async (input: RequestInfo | URL): Promise<Response> => {
      if (String(input).startsWith('/api/go-to')) return hatchSays(200, { rows: [row('HA-1', 'Mend', 1, 'To Do')], more: false });
      throw new TypeError('Failed to fetch');
    });
    const find = createFindTickets({ api: createApi(fetch), isOnline: () => true });

    expect(await find('gate')).toEqual({ kind: 'no-signal' });
  });

  it('fails where Hatch answers and it is not an answer to read', async () => {
    const broken = createFindTickets({ api: createApi(vi.fn(async () => hatchSays(500))), isOnline: () => true });
    const odd = createFindTickets({ api: createApi(vi.fn(async () => hatchSays(200, { rows: 'none' }))), isOnline: () => true });

    expect(await broken('gate')).toEqual({ kind: 'failed' });
    expect(await odd('gate')).toEqual({ kind: 'failed' });
  });

  describe('with landed offered, to name a ticket in a note', () => {
    it('keeps a ticket that has landed or been deferred, and reads no statuses', async () => {
      const { find, seen } = setup([row('HA-1', 'Mend the gate', 1, 'To Do'), row('HA-2', 'Paint the shed', 3, 'Done'), row('HA-3', 'Someday', 4, 'Backlog')]);

      expect(await find('a', { landed: true })).toEqual({
        kind: 'ok',
        tickets: [
          { key: 'HA-1', title: 'Mend the gate', column: 'To Do' },
          { key: 'HA-2', title: 'Paint the shed', column: 'Done' },
          { key: 'HA-3', title: 'Someday', column: 'Backlog' },
        ],
      });
      expect(seen).not.toContain('/api/statuses');
    });

    it('still leaves out a ticket the scope does not reach', async () => {
      const { find } = setup([row('HA-4', 'Not yours', 1, 'To Do', { outOfScope: true }), row('HA-5', 'Mine', 3, 'Done')]);

      expect(await find('a', { landed: true })).toEqual({ kind: 'ok', tickets: [{ key: 'HA-5', title: 'Mine', column: 'Done' }] });
    });

    it('needs signal as ever, and asks nothing without it', async () => {
      const { find, fetch } = setup([], { online: false });

      expect(await find('a', { landed: true })).toEqual({ kind: 'no-signal' });
      expect(fetch).not.toHaveBeenCalled();
    });

    it('is not what a plain search does', async () => {
      const { find } = setup([row('HA-2', 'Paint the shed', 3, 'Done')]);

      expect(await find('a')).toEqual({ kind: 'ok', tickets: [] });
    });
  });
});
