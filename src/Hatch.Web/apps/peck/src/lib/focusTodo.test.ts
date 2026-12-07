import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { closedSentence, focusPosition, isMine, nextTodo, topTodo } from './focusTodo';
import { shapeList } from './listShape';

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
  tickets: [],
  comments: [],
  events: [],
  ...overrides,
});

const mary = { kind: 'person', id: 'p1', name: 'Mary' };
const theo = { kind: 'person', id: 'p2', name: 'Theo' };

describe('isMine', () => {
  it('is true for a todo nobody has, and for the owner’s own', () => {
    expect(isMine(todo('A'), 'Mary')).toBe(true);
    expect(isMine(todo('A', { assignee: mary }), 'Mary')).toBe(true);
  });

  it('is false for a todo an agent has, so Focus passes over it', () => {
    expect(isMine(todo('A', { assignee: { kind: 'key', id: 'k1', name: 'mary-agent' } }), 'Mary')).toBe(false);
  });

  it('is false for a todo given to somebody else', () => {
    expect(isMine(todo('A', { assignee: theo }), 'Mary')).toBe(false);
  });
});

describe('topTodo', () => {
  it('is the first todo above the line, in rank order', () => {
    expect(topTodo({ before: [todo('A'), todo('B')] }, 'Mary')?.key).toBe('A');
  });

  it('skips a todo somebody else has, and keeps the owner’s and nobody’s', () => {
    expect(topTodo({ before: [todo('A', { assignee: theo }), todo('B', { assignee: mary }), todo('C')] }, 'Mary')?.key).toBe('B');
    expect(topTodo({ before: [todo('A', { assignee: theo }), todo('C')] }, 'Mary')?.key).toBe('C');
  });

  it('is undefined with nothing above the line, or nothing of the person’s there', () => {
    expect(topTodo({ before: [] }, 'Mary')).toBeUndefined();
    expect(topTodo({ before: [todo('A', { assignee: theo })] }, 'Mary')).toBeUndefined();
  });

  it('never chooses a todo waiting on a ticket, which the list’s shape folds away', () => {
    const waiting = todo('A', { tickets: [{ key: 'HA-1', title: 'Wait', column: 'In Progress', landed: false, waits: true }] });
    const full = {
      key: 'AAA',
      name: 'Chores',
      members: [],
      todayAfterKey: 'B',
      open: [waiting, todo('B')],
      closed: [],
      askedByNames: [],
      mark: 'm1',
      asOf: '2026-12-05T12:00:00Z',
    };
    const shape = shapeList(full, new Date('2026-12-05T12:00:00Z'));

    expect(shape.waiting.map((one) => one.key)).toEqual(['A']);
    expect(topTodo(shape, 'Mary')?.key).toBe('B');
  });
});

describe('nextTodo', () => {
  const A = todo('A');
  const B = todo('B');
  const C = todo('C');
  const D = todo('D');
  const order = ['A', 'B', 'C', 'D'];
  const none = new Set<string>();

  it('is the next one below this one, in the middle of the line', () => {
    expect(nextTodo({ order, before: [A, B, C, D], from: 'B', ownerName: 'Mary', passed: none })?.key).toBe('C');
  });

  it('goes round to the top from the last one', () => {
    expect(nextTodo({ order, before: [A, B, C, D], from: 'D', ownerName: 'Mary', passed: none })?.key).toBe('A');
  });

  it('skips a todo somebody else has', () => {
    const C2 = todo('C', { assignee: theo });
    expect(nextTodo({ order, before: [A, B, C2, D], from: 'B', ownerName: 'Mary', passed: none })?.key).toBe('D');
  });

  it('skips the ones passed over, and is undefined when every other one was', () => {
    expect(nextTodo({ order, before: [A, B, C, D], from: 'B', ownerName: 'Mary', passed: new Set(['C']) })?.key).toBe('D');
    expect(nextTodo({ order, before: [A, B, C, D], from: 'B', ownerName: 'Mary', passed: new Set(['A', 'C', 'D']) })).toBeUndefined();
  });

  it('is undefined for a line of one, whose only todo is this one', () => {
    expect(nextTodo({ order: ['A'], before: [A], from: 'A', ownerName: 'Mary', passed: none })).toBeUndefined();
  });

  it('starts at the top for a todo opened from below the line', () => {
    expect(nextTodo({ order, before: [A, B, C, D], from: 'Z', ownerName: 'Mary', passed: none })?.key).toBe('A');
  });

  it('finds the next from a stale order once the todo has closed and left the line', () => {
    expect(nextTodo({ order, before: [A, C, D], from: 'B', ownerName: 'Mary', passed: none })?.key).toBe('C');
    expect(nextTodo({ order, before: [A, B, C], from: 'D', ownerName: 'Mary', passed: none })?.key).toBe('A');
  });

  it('skips one that left the line since, and takes one that joined it last', () => {
    const E = todo('E');
    expect(nextTodo({ order, before: [A, B, D], from: 'B', ownerName: 'Mary', passed: none })?.key).toBe('D');
    expect(nextTodo({ order: ['A', 'B'], before: [A, B, E], from: 'B', ownerName: 'Mary', passed: new Set(['A']) })?.key).toBe('E');
  });
});

describe('focusPosition', () => {
  const shape = { before: [todo('A'), todo('B'), todo('C')], doneToday: 1 };

  it('counts the todos done today and those above the line down to this one', () => {
    expect(focusPosition(shape, 'A')).toEqual({ n: 2, of: 4 });
    expect(focusPosition(shape, 'C')).toEqual({ n: 4, of: 4 });
  });

  it('is null for a todo that is not above the line', () => {
    expect(focusPosition(shape, 'Z')).toBeNull();
    expect(focusPosition({ before: [], doneToday: 2 }, 'A')).toBeNull();
  });
});

describe('closedSentence', () => {
  const event = (actor: string) => ({ id: 1, kind: 'status_changed', actor, at: '2026-12-05T10:00:00Z' }) as ShownTodo['events'][number];

  it('is null for an open todo, and for one closed here', () => {
    expect(closedSentence(todo('A'), 'Mary')).toBeNull();
    expect(closedSentence(todo('A', { state: 'dropped', closedHere: true }), 'Mary')).toBeNull();
  });

  it('names who marked it done or dropped it', () => {
    expect(closedSentence(todo('A', { state: 'done', events: [event('Theo')] }), 'Mary')).toBe('Theo marked this done.');
    expect(closedSentence(todo('A', { state: 'dropped', events: [event('Theo')] }), 'Mary')).toBe('Theo dropped this.');
  });

  it('says another device where the owner did it, or nobody is named', () => {
    expect(closedSentence(todo('A', { state: 'done', events: [event('Mary')] }), 'Mary')).toBe('Closed on another device.');
    expect(closedSentence(todo('A', { state: 'done' }), 'Mary')).toBe('Closed on another device.');
  });
});
