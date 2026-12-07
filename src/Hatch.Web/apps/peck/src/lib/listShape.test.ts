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
  tickets: [],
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

  describe('waiting on Hatch', () => {
    const waits = [{ key: 'HA-1', title: 'T', column: 'To Do', landed: false, waits: true }];

    it('takes a todo that waits out of both halves, into its own list in rank order', () => {
      const [a, b, c, d] = [todo('A'), todo('B', { tickets: waits }), todo('C'), todo('D', { tickets: waits })];
      const shape = shapeList(list([a, b, c, d], [], 'C'), now);

      expect(shape.before).toEqual([a, c]);
      expect(shape.next).toEqual([]);
      expect(shape.waiting).toEqual([b, d]);
      expect(shape.toGo).toBe(2);
    });

    it('still splits the rest at a line that sits under a todo now waiting', () => {
      const [a, b, c] = [todo('A'), todo('B', { tickets: waits }), todo('C')];
      const shape = shapeList(list([a, b, c], [], 'B'), now);

      expect(shape.before).toEqual([a]);
      expect(shape.next).toEqual([c]);
      expect(shape.waiting).toEqual([b]);
    });

    it('keeps a todo that names a ticket and does not wait in the rank', () => {
      const plain = todo('A', { tickets: [{ ...waits[0], waits: false }] });
      const shape = shapeList(list([plain], [], null), now);

      expect(shape.next).toEqual([plain]);
      expect(shape.waiting).toEqual([]);
    });

    it('keeps a todo waiting until the last ticket has landed', () => {
      const two = todo('A', { tickets: [{ ...waits[0], landed: true }, { ...waits[0], key: 'HA-2' }] });
      const landed = todo('B', { tickets: [{ ...waits[0], landed: true }, { ...waits[0], key: 'HA-2', landed: true }] });
      const shape = shapeList(list([two, landed], [], null), now);

      expect(shape.waiting).toEqual([two]);
      expect(shape.next).toEqual([landed]);
    });

    it('folds a todo in the inbox that waits, out of both halves', () => {
      const inbox = todo('A', { inInbox: true, tickets: waits });
      const shape = shapeList(list([inbox], [], null), now);

      expect(shape.waiting).toEqual([inbox]);
      expect(shape.before).toEqual([]);
      expect(shape.next).toEqual([]);
      expect(shape.toGo).toBe(0);
    });

    it('leaves an inbox todo that waits on nothing out of the fold', () => {
      const shape = shapeList(list([todo('A', { inInbox: true })], [], null), now);

      expect(shape.waiting).toEqual([]);
    });

    it('puts the inbox ones after the placed ones, oldest first', () => {
      const newer = todo('N', { inInbox: true, tickets: waits, createdAt: '2026-12-03T09:00:00Z' });
      const older = todo('O', { inInbox: true, tickets: waits, createdAt: '2026-12-02T09:00:00Z' });
      const placed = todo('P', { tickets: waits });
      const shape = shapeList(list([newer, older, placed], [], null), now);

      expect(shape.waiting.map((one) => one.key)).toEqual(['P', 'O', 'N']);
    });

    it('does not fold a done todo that waits', () => {
      const closed = todo('C', { state: 'done', closedAt: '2026-12-04T09:00:00Z', tickets: waits });

      expect(shapeList(list([], [closed], null), now).waiting).toEqual([]);
    });

    it('takes a todo whose ticket is filing into the fold, out of the counts', () => {
      const filing = { project: 'HA', type: 'story' };
      const [a, b, c] = [todo('A'), todo('B', { filing }), todo('C', { inInbox: true, filing })];
      const shape = shapeList(list([a, b, c], [], 'B'), now);

      expect(shape.waiting).toEqual([b, c]);
      expect(shape.before).toEqual([a]);
      expect(shape.toGo).toBe(1);
      expect(shape.next).toEqual([]);
    });

    it('still splits the rest at a line under a todo that is waiting', () => {
      const [a, b, c, d] = [todo('A'), todo('B', { filing: { project: 'HA', type: 'story' } }), todo('C'), todo('D')];
      const shape = shapeList(list([a, b, c, d], [], 'B'), now);

      expect(shape.before).toEqual([a]);
      expect(shape.next).toEqual([c, d]);
      expect(shape.waiting).toEqual([b]);
    });
  });

  describe('with your agent', () => {
    const members = [
      { personId: 'p1', name: 'Mary Peck', role: 'owner', agent: 'mary-agent' },
      { personId: 'p2', name: 'Sam', role: 'member', agent: 'sam-agent' },
    ];
    const mine = { kind: 'key', id: 'k1', name: 'mary-agent' };
    const sams = { kind: 'key', id: 'k2', name: 'sam-agent' };
    const withMembers = (open: ShownTodo[], todayAfterKey: string | null = null): ShownList['full'] => ({ ...list(open, [], todayAfterKey), members });

    it('takes the reader’s own agent’s placed and inbox todos into the fold alone, placed first, then the inbox oldest first', () => {
      const a = todo('A');
      const placed = todo('P', { assignee: mine });
      const newer = todo('N', { assignee: mine, inInbox: true, createdAt: '2026-12-03T09:00:00Z' });
      const older = todo('O', { assignee: mine, inInbox: true, createdAt: '2026-12-02T09:00:00Z' });
      const shape = shapeList(withMembers([a, newer, placed, older], 'P'), now, 'Mary Peck');

      expect(shape.agent).toEqual([placed, older, newer]);
      expect(shape.before).toEqual([a]);
      expect(shape.next).toEqual([]);
      expect(shape.waiting).toEqual([]);
    });

    it('leaves them out of the count of what is left to go', () => {
      const shape = shapeList(withMembers([todo('A'), todo('P', { assignee: mine })], 'P'), now, 'Mary Peck');

      expect(shape.toGo).toBe(1);
    });

    it('leaves another member’s agent’s todo where it is, for the reader', () => {
      const other = todo('S', { assignee: sams });
      const shape = shapeList(withMembers([other], 'S'), now, 'Mary Peck');

      expect(shape.before).toEqual([other]);
      expect(shape.agent).toEqual([]);
    });

    it('folds nothing before the reader is known', () => {
      const held = todo('P', { assignee: mine });
      const shape = shapeList(withMembers([held], 'P'), now);

      expect(shape.before).toEqual([held]);
      expect(shape.agent).toEqual([]);
    });

    it('puts a todo that is with the agent and waits on a ticket in the agent’s fold alone', () => {
      const waits = [{ key: 'HA-1', title: 'T', column: 'To Do', landed: false, waits: true }];
      const both = todo('B', { assignee: mine, tickets: waits });
      const shape = shapeList(withMembers([both], null), now, 'Mary Peck');

      expect(shape.agent).toEqual([both]);
      expect(shape.waiting).toEqual([]);
      expect(shape.before).toEqual([]);
      expect(shape.next).toEqual([]);
    });

    it('does not fold a done todo, and still splits at a line under a todo that is out', () => {
      const [a, p, c] = [todo('A'), todo('P', { assignee: mine }), todo('C')];
      const closed = todo('D', { assignee: mine, state: 'done', closedAt: '2026-12-04T09:00:00Z' });
      const shape = shapeList({ ...withMembers([a, p, c], 'P'), closed: [closed] }, now, 'Mary Peck');

      expect(shape.agent).toEqual([p]);
      expect(shape.before).toEqual([a]);
      expect(shape.next).toEqual([c]);
    });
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
