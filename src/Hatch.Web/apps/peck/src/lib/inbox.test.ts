import { describe, expect, it } from 'vitest';
import type { ShownList, ShownTodo } from '../keep';
import { inboxCounts, myInbox } from './inbox';

const todo = (key: string, overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key,
  title: key,
  state: 'open',
  inInbox: true,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00Z',
  closedAt: null,
  tickets: [],
  comments: [],
  events: [],
  ...overrides,
});

const list = (open: ShownTodo[]): ShownList['full'] => ({
  key: 'AAA',
  name: 'Chores',
  members: [],
  todayAfterKey: null,
  open,
  closed: [],
  askedByNames: [],
  mark: 'm1',
  asOf: '2026-12-05T12:00:00Z',
});

describe('myInbox', () => {
  it('leaves out a todo an agent has, whoever’s, since a key is neither the reader nor nobody', () => {
    const held = todo('A', { assignee: { kind: 'key', id: 'k1', name: 'mary-agent' } });

    expect(myInbox(list([held, todo('B')]), 'Mary Peck').map((one) => one.key)).toEqual(['B']);
  });

  it('leaves out an inbox todo that waits on a ticket not yet landed, which is in the fold', () => {
    const waits = { key: 'HA-1', title: 'T', column: 'To Do', landed: false, waits: true };
    const full = list([todo('A', { tickets: [waits] }), todo('B', { tickets: [{ ...waits, landed: true }] }), todo('C')]);

    expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['B', 'C']);
  });

  it('holds an inbox todo nobody has', () => {
    const full = list([todo('A')]);

    expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['A']);
  });

  it('holds an inbox todo that is the owner’s own', () => {
    const full = list([todo('A', { assignee: { kind: 'person', id: 'p1', name: 'Mary' } })]);

    expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['A']);
  });

  it('leaves out an inbox todo given to somebody else', () => {
    const full = list([todo('A', { assignee: { kind: 'person', id: 'p2', name: 'Theo' } })]);

    expect(myInbox(full, 'Mary')).toEqual([]);
  });

  it('leaves out a todo already placed', () => {
    const full = list([todo('A', { inInbox: false })]);

    expect(myInbox(full, 'Mary')).toEqual([]);
  });

  it('leaves out a todo waiting on Hatch, filing or not yet landed', () => {
    const waits = [{ key: 'HA-1', title: 'T', column: 'To Do', landed: false, waits: true }];
    const full = list([
      todo('A', { filing: { project: 'HA', type: 'story' } }),
      todo('B', { tickets: waits }),
      todo('C', { tickets: [{ ...waits[0], landed: true }] }),
      todo('D'),
    ]);

    expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['C', 'D']);
  });

  it('is oldest first', () => {
    const full = list([
      todo('A', { createdAt: '2026-12-01T09:00:00Z' }),
      todo('B', { createdAt: '2026-12-01T08:00:00Z' }),
      todo('C', { createdAt: '2026-12-01T10:00:00Z' }),
    ]);

    expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['B', 'A', 'C']);
  });

  describe('a todo that came back because its ticket landed', () => {
    const landedTicket = { key: 'HA-1', title: 'T', column: 'Review', landed: true, waits: true, place: 4, places: 5 };
    const back = (key: string, at: string, overrides: Partial<ShownTodo> = {}) =>
      todo(key, {
        createdAt: '2026-11-01T09:00:00Z',
        tickets: [landedTicket],
        events: [{ id: 1, actor: 'Hatch', kind: 'inbox_changed', payload: { to: at, reason: 'landed' }, at }],
        ...overrides,
      });

    it('goes first, the most recently landed first, ahead of the new asks, which keep their order', () => {
      const full = list([
        todo('N2', { createdAt: '2026-12-02T09:00:00Z' }),
        back('L1', '2026-12-03T09:00:00Z'),
        todo('N1', { createdAt: '2026-12-01T09:00:00Z' }),
        back('L2', '2026-12-04T09:00:00Z'),
      ]);

      expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['L2', 'L1', 'N1', 'N2']);
    });

    it('is in the inbox by the same rule: the owner’s or nobody’s', () => {
      const given = { kind: 'person', id: 'p2', name: 'Theo' };
      const full = list([back('L1', '2026-12-03T09:00:00Z', { assignee: given }), back('L2', '2026-12-04T09:00:00Z')]);

      expect(myInbox(full, 'Mary').map((one) => one.key)).toEqual(['L2']);
    });

    it('is out of it once placed, and back in the fold when its ticket is reopened', () => {
      const reopened = { ...landedTicket, landed: false, column: 'In Progress', place: 3 };
      const full = list([back('L1', '2026-12-03T09:00:00Z', { inInbox: false }), back('L2', '2026-12-04T09:00:00Z', { tickets: [reopened] })]);

      expect(myInbox(full, 'Mary')).toEqual([]);
    });
  });
});

describe('inboxCounts', () => {
  it('counts them all, and says how many came back landed, and how many of those were shelved', () => {
    const landed = { key: 'HA-1', title: 'T', column: 'Review', landed: true, waits: true, place: 4, places: 5 };
    const full = list([todo('N'), todo('L', { tickets: [landed] }), todo('S', { tickets: [{ ...landed, place: 0, column: 'Parked' }] })]);

    expect(inboxCounts(full, 'Mary')).toEqual({ count: 3, landed: 2, shelved: 1 });
  });
});
