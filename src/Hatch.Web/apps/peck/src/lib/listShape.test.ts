import { describe, expect, it } from 'vitest';
import type { ShownList, ShownTodo } from '../keep';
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
  linkedTicket: null,
  comments: [],
  events: [],
  ...overrides,
});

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

const now = new Date('2026-12-05T12:00:00Z');

describe('shapeList', () => {
  it('splits the placed todos at the line, the line itself counted before', () => {
    const [a, b, c] = [todo('A'), todo('B'), todo('C')];
    const shape = shapeList(list([a, b, c], [], 'B'), now);

    expect(shape.before).toEqual([a, b]);
    expect(shape.next).toEqual([c]);
    expect(shape.toGo).toBe(2);
  });

  it('puts the line at the top when it has no todo', () => {
    const [a, b] = [todo('A'), todo('B')];
    const shape = shapeList(list([a, b], [], null), now);

    expect(shape.before).toEqual([]);
    expect(shape.next).toEqual([a, b]);
    expect(shape.toGo).toBe(0);
  });

  it('treats a stale line key, naming a todo no longer placed, as no line', () => {
    const [a, b] = [todo('A'), todo('B')];
    const shape = shapeList(list([a, b], [], 'GONE'), now);

    expect(shape.before).toEqual([]);
    expect(shape.next).toEqual([a, b]);
  });

  it('leaves the inbox out of both sections', () => {
    const [a, b] = [todo('A'), todo('B', { inInbox: true })];
    const shape = shapeList(list([a, b], [], 'A'), now);

    expect(shape.before).toEqual([a]);
    expect(shape.next).toEqual([]);
  });

  it('counts a todo done since local midnight, whoever ticked it, and leaves a dropped one out', () => {
    const today = new Date(2026, 11, 5, 9, 0, 0);
    const done = todo('D', { state: 'done', closedAt: new Date(2026, 11, 5, 6, 0, 0).toISOString() });
    const alsoDone = todo('E', { state: 'done', closedAt: new Date(2026, 11, 5, 0, 0, 1).toISOString() });
    const dropped = todo('F', { state: 'dropped', closedAt: null });
    const shape = shapeList(list([], [done, alsoDone, dropped], null), today);

    expect(shape.doneToday).toBe(2);
  });

  it('does not count a todo done before local midnight', () => {
    const today = new Date(2026, 11, 5, 9, 0, 0);
    const yesterday = todo('D', { state: 'done', closedAt: new Date(2026, 11, 4, 23, 59, 59).toISOString() });
    const shape = shapeList(list([], [yesterday], null), today);

    expect(shape.doneToday).toBe(0);
  });

  it('is local midnight, not UTC midnight', () => {
    // 2026-12-05T04:00Z is 2026-12-04T23:00 local in a zone six hours behind UTC;
    // `now`'s own local midnight is what the injected date carries.
    const local = new Date(2026, 11, 5, 1, 0, 0);
    const beforeLocalMidnight = todo('D', { state: 'done', closedAt: new Date(2026, 11, 4, 23, 0, 0).toISOString() });
    const afterLocalMidnight = todo('E', { state: 'done', closedAt: new Date(2026, 11, 5, 0, 30, 0).toISOString() });

    const shape = shapeList(list([], [beforeLocalMidnight, afterLocalMidnight], null), local);

    expect(shape.doneToday).toBe(1);
  });
});
