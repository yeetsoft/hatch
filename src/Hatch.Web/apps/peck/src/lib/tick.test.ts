import { describe, expect, it } from 'vitest';
import type { ShownList, ShownTodo } from '../keep';
import { closedBy, doneToday, dropChanges, midnightOf, reopenChanges, tickChanges } from './tick';

const todo = (key: string, overrides: Partial<ShownTodo> = {}): ShownTodo => ({
  key,
  title: key,
  state: 'open',
  inInbox: false,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00Z',
  closedAt: null,
  linkedTicket: null,
  comments: [],
  events: [],
  ...overrides,
});

const done = (key: string, closedAt: string | null, overrides: Partial<ShownTodo> = {}) => todo(key, { state: 'done', closedAt, ...overrides });

const list = (open: ShownTodo[], closed: ShownTodo[] = [], todayAfterKey: string | null = null): ShownList['full'] => ({
  key: 'AAA',
  name: 'Chores',
  members: [],
  todayAfterKey,
  open,
  closed,
  askedByNames: [],
  mark: 'm1',
  asOf: '2026-12-05T12:00:00Z',
});

// Local midnight is built from the phone's own zone, so every moment below is too.
const now = new Date(2026, 11, 5, 15, 30);
const at = (hour: number, minute = 0, day = 5) => new Date(2026, 11, day, hour, minute).toISOString();

describe('doneToday', () => {
  it('counts what was done since local midnight, midnight itself included', () => {
    const full = list([], [done('A', at(0, 0)), done('B', at(14, 5)), done('C', new Date(2026, 11, 4, 23, 59, 59, 999).toISOString())]);

    expect(doneToday(full, now).map((one) => one.key)).toEqual(['B', 'A']);
    expect(midnightOf(now)).toBe(new Date(2026, 11, 5).getTime());
  });

  it('is newest first, whatever order the list kept them in', () => {
    const full = list([], [done('A', at(9)), done('B', at(13)), done('C', at(11))]);

    expect(doneToday(full, now).map((one) => one.key)).toEqual(['B', 'C', 'A']);
  });

  it('leaves out a dropped todo and one with no time', () => {
    const full = list([], [todo('A', { state: 'dropped', closedAt: at(10) }), done('B', null), done('C', at(10))]);

    expect(doneToday(full, now).map((one) => one.key)).toEqual(['C']);
  });

  it('moves with the clock it is given, not with Hatch’s', () => {
    const full = list([], [done('A', at(23, 30, 5))]);

    expect(doneToday(full, now)).toHaveLength(1);
    expect(doneToday(full, new Date(2026, 11, 6, 0, 5))).toHaveLength(0);
  });

  it('does not alter the list it is given', () => {
    const closed = [done('A', at(9)), done('B', at(13))];
    doneToday(list([], closed), now);

    expect(closed.map((one) => one.key)).toEqual(['A', 'B']);
  });
});

describe('tickChanges', () => {
  it('ticks the todo done, naming nothing else', () => {
    expect(tickChanges(list([todo('A'), todo('B')]), 'A')?.done).toEqual({ kind: 'state', todo: 'A', state: 'done' });
  });

  it('puts a todo back between the placed todos it stood between', () => {
    const full = list([todo('A'), todo('B'), todo('C')]);

    expect(tickChanges(full, 'B')?.undo).toEqual([{ kind: 'state', todo: 'B', state: 'open', afterKey: 'A', beforeKey: 'C' }]);
  });

  it('skips the inbox when it looks for neighbours', () => {
    const full = list([todo('A'), todo('I', { inInbox: true }), todo('B'), todo('C')]);

    expect(tickChanges(full, 'B')?.undo).toEqual([{ kind: 'state', todo: 'B', state: 'open', afterKey: 'A', beforeKey: 'C' }]);
  });

  it('names one neighbour where the todo is first or last', () => {
    const full = list([todo('A'), todo('B')]);

    expect(tickChanges(full, 'A')?.undo).toEqual([{ kind: 'state', todo: 'A', state: 'open', beforeKey: 'B' }]);
    expect(tickChanges(full, 'B')?.undo).toEqual([{ kind: 'state', todo: 'B', state: 'open', afterKey: 'A' }]);
  });

  it('puts the only placed todo back at the top of the rank, not into the inbox', () => {
    const full = list([todo('I', { inInbox: true }), todo('A')]);

    expect(tickChanges(full, 'A')?.undo).toEqual([
      { kind: 'state', todo: 'A', state: 'open' },
      { kind: 'place', todo: 'A', above: [], below: [] },
    ]);
  });

  it('puts the line back under a todo that had it, since closing the todo steps the line up', () => {
    const full = list([todo('A'), todo('B'), todo('C')], [], 'B');

    expect(tickChanges(full, 'B')?.undo).toEqual([
      { kind: 'state', todo: 'B', state: 'open', afterKey: 'A', beforeKey: 'C' },
      { kind: 'today', list: 'AAA', after: 'B' },
    ]);
  });

  it('leaves the line alone where it stood under another todo', () => {
    const full = list([todo('A'), todo('B'), todo('C')], [], 'A');

    expect(tickChanges(full, 'C')?.undo).toEqual([{ kind: 'state', todo: 'C', state: 'open', afterKey: 'B' }]);
  });

  it('is nothing for a todo the list does not hold', () => {
    expect(tickChanges(list([todo('A')]), 'Z')).toBeNull();
  });
});

describe('reopenChanges', () => {
  it('opens the todo before the first placed one, and leaves a line that is already set', () => {
    const full = list([todo('A'), todo('B')], [done('D', at(9))], 'A');

    expect(reopenChanges(full, 'D')).toEqual([{ kind: 'state', todo: 'D', state: 'open', beforeKey: 'A' }]);
  });

  it('skips the inbox for the first placed todo', () => {
    const full = list([todo('I', { inInbox: true }), todo('A')], [done('D', at(9))], 'A');

    expect(reopenChanges(full, 'D')).toEqual([{ kind: 'state', todo: 'D', state: 'open', beforeKey: 'A' }]);
  });

  it('puts the line under it where the list has none, so it lands in Before the line', () => {
    const full = list([todo('A')], [done('D', at(9))], null);

    expect(reopenChanges(full, 'D')).toEqual([
      { kind: 'state', todo: 'D', state: 'open', beforeKey: 'A' },
      { kind: 'today', list: 'AAA', after: 'D' },
    ]);
  });

  it('takes a line under a todo that is no longer placed as no line', () => {
    const full = list([todo('A')], [done('D', at(9))], 'gone');

    expect(reopenChanges(full, 'D')?.at(-1)).toEqual({ kind: 'today', list: 'AAA', after: 'D' });
  });

  it('places it at the top, and sets the line, where nothing is placed at all', () => {
    const full = list([todo('I', { inInbox: true })], [done('D', at(9))], null);

    expect(reopenChanges(full, 'D')).toEqual([
      { kind: 'state', todo: 'D', state: 'open' },
      { kind: 'place', todo: 'D', above: [], below: [] },
      { kind: 'today', list: 'AAA', after: 'D' },
    ]);
  });

  it('opens a dropped todo the same way as a done one', () => {
    const full = list([todo('A'), todo('B')], [todo('X', { state: 'dropped' })], 'A');

    expect(reopenChanges(full, 'X')).toEqual([{ kind: 'state', todo: 'X', state: 'open', beforeKey: 'A' }]);
  });

  it('is nothing for an open todo, or one the list does not hold', () => {
    const full = list([todo('A'), todo('I', { inInbox: true })], [todo('X', { state: 'dropped' })]);

    expect(reopenChanges(full, 'A')).toBeNull();
    expect(reopenChanges(full, 'I')).toBeNull();
    expect(reopenChanges(full, 'Z')).toBeNull();
  });
});

describe('dropChanges', () => {
  it('drops the todo, naming nothing else', () => {
    expect(dropChanges(list([todo('A'), todo('B')]), 'A')?.done).toEqual({ kind: 'state', todo: 'A', state: 'dropped' });
  });

  it('puts a placed todo back between the neighbours it stood between, as a tick does', () => {
    const full = list([todo('A'), todo('B'), todo('C')]);

    expect(dropChanges(full, 'B')?.undo).toEqual(tickChanges(full, 'B')?.undo);
    expect(dropChanges(full, 'B')?.undo).toEqual([{ kind: 'state', todo: 'B', state: 'open', afterKey: 'A', beforeKey: 'C' }]);
  });

  it('puts the only placed todo back at the top of the rank, and the line back under a todo that had it', () => {
    expect(dropChanges(list([todo('A')]), 'A')?.undo).toEqual([
      { kind: 'state', todo: 'A', state: 'open' },
      { kind: 'place', todo: 'A', above: [], below: [] },
    ]);
    expect(dropChanges(list([todo('A'), todo('B')], [], 'B'), 'B')?.undo).toEqual([
      { kind: 'state', todo: 'B', state: 'open', afterKey: 'A' },
      { kind: 'today', list: 'AAA', after: 'B' },
    ]);
  });

  it('drops a todo in the inbox with no place to put back, so it returns to the inbox', () => {
    const full = list([todo('I', { inInbox: true }), todo('A')]);

    expect(dropChanges(full, 'I')?.undo).toEqual([{ kind: 'state', todo: 'I', state: 'open' }]);
  });

  it('is nothing for a done or a dropped todo, or one the list does not hold', () => {
    const full = list([todo('A')], [done('D', at(9)), todo('X', { state: 'dropped' })]);

    expect(dropChanges(full, 'D')).toBeNull();
    expect(dropChanges(full, 'X')).toBeNull();
    expect(dropChanges(full, 'Z')).toBeNull();
  });
});

describe('closedBy', () => {
  const event = (id: number, actor: string, at: string, kind = 'status_changed') => ({ id, actor, kind, payload: null, at });

  it('is nobody for a tick made on this phone, whatever the older events say', () => {
    const ticked = done('A', at(9), { closedHere: true, events: [event(1, 'Dana', at(8))] });

    expect(closedBy(ticked, 'Mary')).toBeUndefined();
  });

  it('names the actor of the newest status change when it is not the owner', () => {
    const ticked = done('A', at(9), { events: [event(1, 'Mary', at(7)), event(2, 'Dana', at(9)), event(3, 'Mary', at(8), 'comment')] });

    expect(closedBy(ticked, 'Mary')).toBe('Dana');
  });

  it('is nobody where the owner ticked it', () => {
    expect(closedBy(done('A', at(9), { events: [event(1, 'Dana', at(7)), event(2, 'Mary', at(9))] }), 'Mary')).toBeUndefined();
  });

  it('is nobody before the owner is known, and where there is no status change', () => {
    expect(closedBy(done('A', at(9), { events: [event(1, 'Dana', at(9))] }), undefined)).toBeUndefined();
    expect(closedBy(done('A', at(9), { events: [event(1, 'Dana', at(9), 'created')] }), 'Mary')).toBeUndefined();
  });
});
