import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { isMine, topTodo } from './focusTodo';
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
