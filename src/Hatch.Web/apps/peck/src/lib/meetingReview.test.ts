import { describe, expect, it } from 'vitest';
import type { ShownList, ShownTodo } from '../keep';
import type { Meeting } from '../keep/meeting';
import { choiceChanges, countsOf, countsWords, finishReview, repeatRows, reviewRows, type Writing } from './meetingReview';

const at = Date.UTC(2026, 11, 6, 9, 0);

const todo = (key: string, overrides: Partial<ShownTodo> = {}): ShownTodo =>
  ({ key, title: `Todo ${key}`, state: 'open', inInbox: true, assignee: null, ...overrides }) as unknown as ShownTodo;

const list = (open: ShownTodo[], closed: ShownTodo[] = [], madeKeys?: Record<string, string>): ShownList =>
  ({ key: 'AAA', madeKeys, full: { key: 'AAA', members: [], todayAfterKey: null, open, closed } }) as unknown as ShownList;

const meeting = (notes: Meeting['notes']): Meeting => ({ list: 'AAA', name: 'Weekly', startedAt: at, people: [], asking: null, notes });

describe('reviewRows', () => {
  const notes = [
    { id: 'm1', at, title: 'Order seed' },
    { id: 'c1', at, title: 'Price it again', again: { todo: 'AAA-1' } },
    { id: 'm2', at, title: 'Call Omar' },
  ];

  it('is one row per todo made, in order, and none for a line counted again', () => {
    const rows = reviewRows(meeting(notes), list([todo('m1', { title: 'Order the seed' }), todo('m2')]));

    expect(rows.map((row) => row.note.id)).toEqual(['m1', 'm2']);
    expect(rows[0]).toMatchObject({ title: 'Order the seed', open: true });
  });

  it('finds a todo by the id of its make before Hatch has answered, and by its real key after', () => {
    const before = reviewRows(meeting([notes[0]]), list([todo('m1')]));
    const after = reviewRows(meeting([notes[0]]), list([todo('AAA-9')], [], { m1: 'AAA-9' }));

    expect(before[0].todo?.key).toBe('m1');
    expect(after[0].todo?.key).toBe('AAA-9');
  });

  it('lists a todo someone closed, or one that is gone, with no choices', () => {
    const rows = reviewRows(meeting([notes[0], notes[2]]), list([], [todo('m1', { state: 'done' })]));

    expect(rows.map((row) => row.open)).toEqual([false, false]);
    expect(rows[1]).toMatchObject({ todo: undefined, title: 'Call Omar' });
  });

  it('lists the notes with no choices while the list is not read', () => {
    expect(reviewRows(meeting([notes[0]]), undefined)).toEqual([{ note: notes[0], todo: undefined, title: 'Order seed', open: false }]);
  });
});

describe('repeatRows', () => {
  const again = { id: 'c1', at, title: 'Price it again', again: { todo: 'AAA-1' } };

  it('names the todo each was counted against', () => {
    const rows = repeatRows(meeting([{ id: 'm1', at, title: 'x' }, again]), list([todo('AAA-1', { title: 'Price the Android work' })]));

    expect(rows).toEqual([{ note: again, title: 'Price it again', against: 'Price the Android work' }]);
  });

  it('falls back to the line itself where the todo is not found', () => {
    expect(repeatRows(meeting([again]), list([]))[0].against).toBe('Price it again');
    expect(repeatRows(meeting([again]), undefined)[0].against).toBe('Price it again');
  });
});

describe('choiceChanges', () => {
  const full = list([todo('m1')]).full;

  it('is nothing for Keep', () => {
    expect(choiceChanges(full, 'm1', { kind: 'keep' })).toEqual([]);
  });

  it('is one drop for Drop, with no move out of the inbox', () => {
    expect(choiceChanges(full, 'm1', { kind: 'drop' })).toEqual([{ kind: 'state', todo: 'm1', state: 'dropped' }]);
  });

  it('is nothing for Drop on a todo that is not open', () => {
    expect(choiceChanges(list([], [todo('m1', { state: 'done' })]).full, 'm1', { kind: 'drop' })).toEqual([]);
  });

  it('is one assign to the person for Give', () => {
    expect(choiceChanges(full, 'm1', { kind: 'give', personId: 'p2', name: 'Theo' })).toEqual([{ kind: 'assign', todo: 'm1', assignee: { kind: 'person', id: 'p2' } }]);
  });
});

describe('countsOf', () => {
  it('counts the todos made and the lines counted again, and the whole minutes run', () => {
    const counts = countsOf(meeting([{ id: 'a', at, title: 'a' }, { id: 'b', at, title: 'b' }, { id: 'c', at, title: 'c', again: { todo: 'x' } }]), at + 12 * 60_000 + 5_000);

    expect(counts).toEqual({ minutes: 12, todos: 2, again: 1 });
  });

  it('says it in words, one todo in the singular', () => {
    expect(countsWords({ minutes: 12, todos: 3, again: 1 })).toBe('12 min · 3 todos · 1 asked again');
    expect(countsWords({ minutes: 0, todos: 1, again: 0 })).toBe('0 min · 1 todo · 0 asked again');
  });
});

describe('finishReview', () => {
  const writings: Writing[] = [
    { key: 'm1', changes: [{ kind: 'state', todo: 'm1', state: 'dropped' }] },
    { key: 'm2', changes: [] },
    { key: 'm3', changes: [{ kind: 'assign', todo: 'm3', assignee: { kind: 'person', id: 'p2' } }] },
  ];

  it('writes each choice in order, then ends the meeting', async () => {
    const seen: string[] = [];

    const done = await finishReview(writings, new Set(), async (one) => void seen.push(`${one.kind}:${'todo' in one ? one.todo : ''}`), async () => void seen.push('end'));

    expect(done).toBe(true);
    expect(seen).toEqual(['state:m1', 'assign:m3', 'end']);
  });

  it('writes nothing, and only ends the meeting, where every row is kept', async () => {
    const seen: string[] = [];

    await finishReview([{ key: 'm1', changes: [] }], new Set(), async () => void seen.push('change'), async () => void seen.push('end'));

    expect(seen).toEqual(['end']);
  });

  it('stops at a failed write, leaves the meeting running, and does not write the same todo twice on a retry', async () => {
    const seen: string[] = [];
    const written = new Set<string>();
    let failing = true;
    const change = async (one: { kind: string }) => {
      if (one.kind === 'assign' && failing) throw new Error('no');
      seen.push(one.kind);
    };
    const end = async () => void seen.push('end');

    expect(await finishReview(writings, written, change, end)).toBe(false);
    expect(seen).toEqual(['state']);

    failing = false;
    expect(await finishReview(writings, written, change, end)).toBe(true);
    expect(seen).toEqual(['state', 'assign', 'end']);
  });

  it('does not say it is done where the meeting could not be ended', async () => {
    expect(await finishReview([], new Set(), async () => {}, async () => Promise.reject(new Error('no')))).toBe(false);
  });
});
