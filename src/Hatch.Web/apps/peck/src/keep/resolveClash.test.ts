import { describe, expect, it } from 'vitest';
import type { Aside, HeldField, QueuedChange } from './changes';
import type { Held, NewChange } from './db';
import { discard, resend, resolveClash } from './resolveClash';

const heldField = (field: string, sent: unknown, now: unknown): HeldField => ({ field, sent, now, by: 'Theo', at: '2026-12-05T10:00:00Z' });

const edit = (seq: number, fields: Record<string, { was?: string | null; to: string }>, overrides: Partial<QueuedChange> = {}): QueuedChange =>
  ({ seq, id: `id-${seq}`, madeAt: 1000, list: 'AAA', kind: 'edit', todo: 'AAA-1', fields, ...overrides }) as QueuedChange;

/** A clash row for an edit of AAA-1, holding the fields named. */
function clashRow(fields: Record<string, { was?: string | null; to: string }>, id = 'row-1', seq = 1): Aside {
  return {
    id,
    seq,
    change: edit(seq, fields, { id }),
    why: { kind: 'clash', held: Object.entries(fields).map(([field, value]) => heldField(field, value.to, 'Theirs')) },
    at: 2000,
  };
}

const held = (overrides: Partial<Held> = {}): Held => ({ lists: [], changes: [], aside: [], owner: undefined, ...overrides });

const pick = (keep: 'mine' | 'theirs', field = 'title'): NewChange =>
  ({ id: 'pick-1', madeAt: 3000, list: '', kind: 'pick', change: 'row-1', field, keep }) as NewChange;

describe('resolveClash', () => {
  it('keeps mine: the row goes and the pick joins the queue', () => {
    const row = clashRow({ title: { was: 'First', to: 'Mine' } });
    const queued = edit(2, { title: { was: 'First', to: 'Later' } });

    const resolution = resolveClash(held({ aside: [row], changes: [queued] }), 'row-1', 'title', 'mine', pick('mine'));

    expect(resolution).toEqual({ deleteAsideId: 'row-1', add: pick('mine') });
  });

  it('keeps theirs: also drops the queued edit of that field, and the pick is still sent', () => {
    const row = clashRow({ title: { was: 'First', to: 'Mine' } });
    const queued = edit(2, { title: { was: 'First', to: 'Later' } });
    const other = edit(3, { dueAt: { was: null, to: '2026-12-24' } });
    const mixed = edit(4, { title: { was: 'First', to: 'Mixed' }, dueAt: { was: null, to: '2026-12-25' } });

    const resolution = resolveClash(held({ aside: [row], changes: [queued, other, mixed] }), 'row-1', 'title', 'theirs', pick('theirs'));

    expect(resolution).toMatchObject({ deleteAsideId: 'row-1', add: pick('theirs'), deleteSeqs: [2] });
    expect(resolution?.rewrite).toEqual([edit(4, { dueAt: { was: null, to: '2026-12-25' } })]);
  });

  it("keeps the row's other field when it holds two, putting the row back without the one answered", () => {
    const row = clashRow({ title: { was: 'First', to: 'Mine' }, dueAt: { was: null, to: '2026-12-24' } });

    const resolution = resolveClash(held({ aside: [row] }), 'row-1', 'title', 'mine', pick('mine'))!;

    expect(resolution.deleteAsideId).toBeUndefined();
    expect(resolution.putAside?.why).toMatchObject({ kind: 'clash', held: [{ field: 'dueAt' }] });
    expect(Object.keys((resolution.putAside!.change as Extract<QueuedChange, { kind: 'edit' }>).fields)).toEqual(['dueAt']);
    expect(resolution.add).toEqual(pick('mine'));
  });

  it('answers a state clash by deleting its row, and theirs drops the queued state', () => {
    const row: Aside = {
      id: 'row-1',
      seq: 1,
      change: { seq: 1, id: 'row-1', madeAt: 1000, list: 'AAA', kind: 'state', todo: 'AAA-1', state: 'done', was: 'open' },
      why: { kind: 'clash', held: [heldField('state', 'done', 'dropped')] },
      at: 2000,
    };
    const queued: QueuedChange = { seq: 2, id: 'id-2', madeAt: 1100, list: 'AAA', kind: 'state', todo: 'AAA-1', state: 'open', was: 'done' };

    const resolution = resolveClash(held({ aside: [row], changes: [queued] }), 'row-1', 'state', 'theirs', pick('theirs', 'state'));

    expect(resolution).toMatchObject({ deleteAsideId: 'row-1', deleteSeqs: [2] });
  });

  it('answers undefined where the row is gone, another window having answered it', () => {
    expect(resolveClash(held(), 'row-1', 'title', 'mine', pick('mine'))).toBeUndefined();
  });
});

describe('resend', () => {
  it('deletes the row and queues its change again, as it was made', () => {
    const change = edit(5, { title: { was: 'First', to: 'Mine' } }, { id: 'refused-1', madeAt: 777 });
    const row: Aside = { id: 'refused-1', seq: 5, change, why: { kind: 'refused', reason: 'No' }, at: 2000 };

    const resolution = resend(held({ aside: [row] }), 'refused-1');

    expect(resolution?.deleteAsideId).toBe('refused-1');
    expect(resolution?.add).toMatchObject({ id: 'refused-1', madeAt: 777, kind: 'edit', todo: 'AAA-1', list: 'AAA' });
    expect(resolution?.add).not.toHaveProperty('seq');
  });

  it('answers undefined where the row is gone', () => {
    expect(resend(held(), 'nope')).toBeUndefined();
  });
});

describe('discard', () => {
  it('deletes the row and adds nothing', () => {
    const row: Aside = { id: 'refused-1', seq: 5, change: edit(5, { title: { to: 'x' } }), why: { kind: 'refused', reason: 'No' }, at: 2000 };

    expect(discard(held({ aside: [row] }), 'refused-1')).toEqual({ deleteAsideId: 'refused-1' });
  });

  it('answers undefined where the row is gone', () => {
    expect(discard(held(), 'nope')).toBeUndefined();
  });
});

describe('resolveClash for a hand-off', () => {
  const handoff: QueuedChange = {
    seq: 1,
    id: 'row-1',
    madeAt: 1000,
    list: 'AAA',
    kind: 'handoff',
    todo: 'AAA-1',
    to: { kind: 'person', id: 'p2' },
    was: null,
  };
  const row: Aside = {
    id: 'row-1',
    seq: 1,
    change: handoff,
    why: { kind: 'clash', held: [heldField('assignee', { to: { kind: 'person', id: 'p2' }, note: '' }, { kind: 'person', id: 'p3', name: 'Ada' })] },
    at: 2000,
  };

  it('drops the row for theirs, and the pick is still sent', () => {
    const resolution = resolveClash(held({ aside: [row] }), 'row-1', 'assignee', 'theirs', pick('theirs', 'assignee'));

    expect(resolution).toEqual({ deleteAsideId: 'row-1', add: pick('theirs', 'assignee') });
  });

  it('makes a pick for mine, which Hatch answers by posting the hand-off again', () => {
    const resolution = resolveClash(held({ aside: [row] }), 'row-1', 'assignee', 'mine', pick('mine', 'assignee'));

    expect(resolution).toEqual({ deleteAsideId: 'row-1', add: pick('mine', 'assignee') });
  });
});
