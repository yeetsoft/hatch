import { describe, expect, it } from 'vitest';
import type { ChangeInput, QueuedChange } from '../keep/changes';
import { apply } from '../keep/overlay';
import type { ShownList, ShownTodo } from '../keep';
import { LINE_ID, rankDrop } from './rankDrop';
import { shapeList } from './listShape';

const L = LINE_ID;
const drop = (before: string[], after: string[], moved: string) => rankDrop({ list: 'AAA', moved, before, after });

describe('rankDrop', () => {
  it('writes nothing for a drop where the row started', () => {
    expect(drop(['A', 'B', L, 'C'], ['A', 'B', L, 'C'], 'B')).toEqual([]);
  });

  it('writes a today change for the line itself, which HA-3026 drags', () => {
    expect(drop(['A', 'B', L, 'C'], ['A', L, 'B', 'C'], L)).toEqual([{ kind: 'today', list: 'AAA', after: 'A' }]);
  });

  it('names the todos a row now sits between, nearest first, never a number', () => {
    expect(drop(['A', 'B', 'C', 'D', L], ['A', 'C', 'B', 'D', L], 'B')).toEqual([{ kind: 'place', todo: 'B', above: ['C', 'A'], below: ['D'] }]);
  });

  it('drops at the top with nothing above', () => {
    expect(drop(['A', 'B', 'C', L], ['C', 'A', 'B', L], 'C')).toEqual([{ kind: 'place', todo: 'C', above: [], below: ['A', 'B'] }]);
  });

  it('drops at the foot with nothing below', () => {
    expect(drop([L, 'A', 'B', 'C'], [L, 'B', 'C', 'A'], 'A')).toEqual([{ kind: 'place', todo: 'A', above: ['C', 'B'], below: [] }]);
  });

  it('names at most five each side, leaving the line out', () => {
    const rows = ['a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j', 'k', 'x'];
    const before = [...rows.slice(0, 5), L, ...rows.slice(5)];
    const after = ['x', ...rows.slice(0, 5), L, ...rows.slice(5, 11)];
    expect(drop(before, after, 'x')).toEqual([{ kind: 'place', todo: 'x', above: [], below: ['a', 'b', 'c', 'd', 'e'] }]);
    const middle = ['a', 'b', 'c', 'd', L, 'e', 'x', 'f', 'g', 'h', 'i', 'j', 'k'];
    const moved = drop([...rows.slice(0, 4), L, ...rows.slice(4)], middle, 'x');
    expect(moved[0]).toEqual({ kind: 'place', todo: 'x', above: ['e', 'd', 'c', 'b', 'a'], below: ['f', 'g', 'h', 'i', 'j'] });
  });

  it('writes only the line where a row crosses it and the rows keep their order', () => {
    // B was under the line and is now over it: no row has a new place, so no place is written.
    expect(drop(['A', 'B', L, 'C'], ['A', L, 'B', 'C'], 'B')).toEqual([{ kind: 'today', list: 'AAA', after: 'A' }]);
  });

  it('lands a row on the far side of the line, both ways', () => {
    // Down: A crosses the line to land after C. Hatch leaves the line under B.
    expect(drop(['A', 'B', L, 'C', 'D'], ['B', L, 'C', 'A', 'D'], 'A')).toEqual([{ kind: 'place', todo: 'A', above: ['C', 'B'], below: ['D'] }]);
    // Up: D crosses the line to land before B. The line stays under B, which D now sits above.
    expect(drop(['A', 'B', L, 'C', 'D'], ['A', 'D', 'B', L, 'C'], 'D')).toEqual([{ kind: 'place', todo: 'D', above: ['A'], below: ['B', 'C'] }]);
  });

  it('says where the line goes when a row is dropped just above it', () => {
    // C keeps its rank slot and only the line passes it.
    expect(drop(['A', 'B', L, 'C', 'D'], ['A', 'B', 'C', L, 'D'], 'C')).toEqual([{ kind: 'today', list: 'AAA', after: 'C' }]);
    // D is lifted from the far side and dropped just above the line: it sits after B as just under it would, so today names it.
    expect(drop(['A', 'B', L, 'C', 'D'], ['A', 'B', 'D', L, 'C'], 'D')).toEqual([
      { kind: 'place', todo: 'D', above: ['B', 'A'], below: ['C'] },
      { kind: 'today', list: 'AAA', after: 'D' },
    ]);
  });

  it('lets the line step up when the row it sits under is moved down', () => {
    // B, the anchor, goes to the foot of Next; Hatch steps the line up to A, which the drop shows.
    expect(drop(['A', 'B', L, 'C', 'D'], ['A', L, 'C', 'D', 'B'], 'B')).toEqual([{ kind: 'place', todo: 'B', above: ['D', 'C', 'A'], below: [] }]);
  });

  it('lets the line step up when the row it sits under is moved up', () => {
    expect(drop(['A', 'B', L, 'C'], ['B', 'A', L, 'C'], 'B')).toEqual([{ kind: 'place', todo: 'B', above: [], below: ['A', 'C'] }]);
    expect(drop(['A', 'B', L, 'C'], ['B', L, 'A', 'C'], 'A')).toEqual([{ kind: 'place', todo: 'A', above: ['B'], below: ['C'] }]);
  });

  it('drops a row into an empty Before, under the line becoming above it', () => {
    // Nothing is today: the line is at the top. A is dragged above it.
    expect(drop([L, 'A', 'B'], ['A', L, 'B'], 'A')).toEqual([{ kind: 'today', list: 'AAA', after: 'A' }]);
    expect(drop([L, 'A', 'B'], ['B', L, 'A'], 'B')).toEqual([
      { kind: 'place', todo: 'B', above: [], below: ['A'] },
      { kind: 'today', list: 'AAA', after: 'B' },
    ]);
  });

  it('drops a row at the end of Before', () => {
    expect(drop(['A', 'B', L, 'C'], ['A', 'B', 'C', L], 'C')).toEqual([{ kind: 'today', list: 'AAA', after: 'C' }]);
  });

  it('takes a row from the only Before row, leaving nothing today', () => {
    expect(drop(['A', L, 'B'], [L, 'A', 'B'], 'A')).toEqual([{ kind: 'today', list: 'AAA', after: '' }]);
  });
});

const todo = (key: string): ShownTodo => ({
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
});

const now = new Date('2026-12-05T12:00:00Z');

/** The order a screen would draw `full`: every placed row, the line among them. */
function orderOf(full: ShownList['full']): string[] {
  const { before, next } = shapeList(full, now);
  return [...before.map((one) => one.key), LINE_ID, ...next.map((one) => one.key)];
}

describe('rankDrop laid over a list', () => {
  const keys = ['a', 'b', 'c', 'd', 'e'];

  for (let line = 0; line <= keys.length; line++) {
    it(`lands every row on the side the drop shows, the line after ${line} rows`, () => {
      const start = [...keys.slice(0, line), LINE_ID, ...keys.slice(line)];

      for (const moved of keys) {
        const rest = start.filter((id) => id !== moved);
        for (let to = 0; to < rest.length + 1; to++) {
          const after = [...rest.slice(0, to), moved, ...rest.slice(to)];

          const full: ShownList['full'] = {
            key: 'AAA',
            name: 'Chores',
            members: [],
            todayAfterKey: line === 0 ? null : keys[line - 1],
            open: keys.map(todo),
            closed: [],
            askedByNames: [],
            mark: 'm',
            asOf: '2026-12-05T12:00:00Z',
          };
          expect(orderOf(full)).toEqual(start);

          const changes = rankDrop({ list: 'AAA', moved, before: start, after });
          changes.forEach((change: ChangeInput, index) => {
            apply(full, { ...change, seq: index + 1, id: `c${index}`, madeAt: 0, list: 'AAA' } as QueuedChange, undefined);
          });

          expect(orderOf(full), `${moved} to ${to} from ${start.join(' ')}`).toEqual(after);
          if (start.join() === after.join()) expect(changes).toEqual([]);
        }
      }
    });
  }
});
