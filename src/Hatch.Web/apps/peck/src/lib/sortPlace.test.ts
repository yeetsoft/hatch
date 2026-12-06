import { describe, expect, it } from 'vitest';
import type { ShownList, ShownTodo } from '../keep';
import { sortPlace } from './sortPlace';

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

const list = (open: ShownTodo[], todayAfterKey: string | null = null): ShownList['full'] => ({
  key: 'AAA',
  name: 'Chores',
  members: [],
  todayAfterKey,
  open,
  closed: [],
  askedByNames: [],
  mark: 'm1',
  asOf: '2026-12-05T12:00:00Z',
});

describe('sortPlace', () => {
  it('today places it between the line and what was after it, and moves the line under it', () => {
    const full = list([todo('X'), todo('N')], 'X');

    expect(sortPlace(full, 'A', 'today', null)).toEqual([
      { kind: 'place', todo: 'A', above: ['X'], below: ['N'] },
      { kind: 'today', list: 'AAA', after: 'A' },
    ]);
  });

  it('later places it between the line and what was after it, and leaves the line alone', () => {
    const full = list([todo('X'), todo('N')], 'X');

    expect(sortPlace(full, 'A', 'later', null)).toEqual([{ kind: 'place', todo: 'A', above: ['X'], below: ['N'] }]);
  });

  it('with no line, today establishes one under the todo just placed', () => {
    const full = list([todo('N')], null);

    expect(sortPlace(full, 'A', 'today', null)).toEqual([
      { kind: 'place', todo: 'A', above: [], below: ['N'] },
      { kind: 'today', list: 'AAA', after: 'A' },
    ]);
  });

  it('with no line and nothing placed, today places it alone and sets the line under it', () => {
    const full = list([], null);

    expect(sortPlace(full, 'A', 'today', null)).toEqual([
      { kind: 'place', todo: 'A', above: [], below: [] },
      { kind: 'today', list: 'AAA', after: 'A' },
    ]);
  });

  it('a second today in a walk stacks after the first, the line moving each time', () => {
    // As ListScreen.tsx would call it: the line read fresh after A was placed and the line moved to it.
    const afterA = list([todo('X'), todo('A'), todo('N')], 'A');

    expect(sortPlace(afterA, 'B', 'today', null)).toEqual([
      { kind: 'place', todo: 'B', above: ['A'], below: ['N'] },
      { kind: 'today', list: 'AAA', after: 'B' },
    ]);
  });

  it('a second later in a walk stacks after the first, read off laterAnchor rather than the line', () => {
    // C was placed just under the line by an earlier `later`; the line itself never moved.
    const afterC = list([todo('X'), todo('C'), todo('N')], 'X');

    expect(sortPlace(afterC, 'D', 'later', 'C')).toEqual([{ kind: 'place', todo: 'D', above: ['C'], below: ['N'] }]);
  });

  it('a later after a today reads the line, not the today item, since laterAnchor has not moved yet', () => {
    // A was placed by a `today` and the line moved under it; laterAnchor is still null.
    const full = list([todo('X'), todo('A'), todo('N')], 'A');

    expect(sortPlace(full, 'C', 'later', null)).toEqual([{ kind: 'place', todo: 'C', above: ['A'], below: ['N'] }]);
  });

  it('a stale line that names no placed todo is treated as none', () => {
    const full = list([todo('N')], 'GONE');

    expect(sortPlace(full, 'A', 'later', null)).toEqual([{ kind: 'place', todo: 'A', above: [], below: ['N'] }]);
  });
});
