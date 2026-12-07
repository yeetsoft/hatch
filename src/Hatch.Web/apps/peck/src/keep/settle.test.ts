import { describe, expect, it } from 'vitest';
import { isWaiting } from '../lib/ticketLinks';
import type { Aside, ChangeResult, QueuedChange } from './changes';
import type { Held } from './db';
import { NEVER_MADE, settle } from './settle';
import { full, summary } from './testKit';
import type { KeptList, Owner } from './types';

const OWNER: Owner = { kind: 'person', name: 'Mary' };

/** A phone holding list AAA (First, Second), with nothing queued or aside, for a test to build on. */
function heldWith(overrides: Partial<Held> = {}): Held {
  const lists: KeptList[] = [
    { key: 'AAA', myRole: 'owner', mark: 'a1', answeredAt: 0, list: summary('AAA'), full: full('AAA', 'a1', ['First', 'Second']) },
  ];
  return { lists, changes: [], aside: [], owner: OWNER, ...overrides };
}

const edit = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'edit' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'edit',
  todo: 'AAA-1',
  fields: { title: { was: 'First', to: 'Renamed' } },
  ...overrides,
});

const make = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'make' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'make',
  fields: { title: 'New' },
  ...overrides,
});

const state = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'state' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'state',
  todo: 'AAA-1',
  state: 'done',
  was: 'open',
  ...overrides,
});

const place = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'place' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'place',
  todo: 'AAA-2',
  above: [],
  below: ['AAA-1'],
  ...overrides,
});

const comment = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'comment' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'comment',
  todo: 'AAA-1',
  body: 'hi',
  ...overrides,
});

const today = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'today' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'today',
  after: 'AAA-1',
  ...overrides,
});

const file = (seq: number, overrides: Partial<Extract<QueuedChange, { kind: 'file' }>> = {}): QueuedChange => ({
  seq,
  id: `id-${seq}`,
  madeAt: 1000,
  list: 'AAA',
  kind: 'file',
  todo: 'AAA-1',
  project: 'HA',
  type: 'story',
  ...overrides,
});

const written = (id: string, key?: string): ChangeResult => ({ id, outcome: 'written', key });
const refused = (id: string, reason: string): ChangeResult => ({ id, outcome: 'refused', reason });

describe('a written change', () => {
  it('leaves the queue and lays itself on the stored list', () => {
    const change = edit(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('id-1')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.aside).toEqual([]);
    expect(plan.lists).toHaveLength(1);
    expect(plan.lists[0].mark).toBe('');
    expect(plan.lists[0].full.open[0].title).toBe('Renamed');
  });

  it('leaves the copy alone for a list it does not hold', () => {
    const change = edit(1, { list: 'ZZZ', todo: 'ZZZ-1' });
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('id-1')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.lists).toEqual([]);
  });

  it('already_written is taken the same as written', () => {
    const change = edit(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [{ id: 'id-1', outcome: 'already_written' }], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.lists[0].full.open[0].title).toBe('Renamed');
  });

  it('matches the result by id, lowercased, never by position', () => {
    const change = edit(1, { id: 'ABC-DEF' });
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('abc-def')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
  });
});

describe('a made todo', () => {
  it('becomes a todo under its key, in the stored list, without madeHere', () => {
    const made = make(1, { id: 'local-1' });
    const held = heldWith({ changes: [made] });

    const plan = settle(held, [made], [written('local-1', 'AAA-9')], 2000);

    const row = plan.lists[0].full.open.find((t) => t.key === 'AAA-9')!;
    expect(row).toBeDefined();
    expect(row.title).toBe('New');
    expect(row).not.toHaveProperty('madeHere');
    expect(plan.lists[0].full.open.some((t) => t.key === 'local-1')).toBe(false);
  });

  it('keeps the key a make was answered under, by its id, beside the list', () => {
    const made = make(1, { id: 'local-1' });
    const held = heldWith({ changes: [made] });

    const plan = settle(held, [made], [written('local-1', 'AAA-9')], 2000);

    expect(plan.lists[0].madeKeys).toEqual({ 'local-1': 'AAA-9' });
  });

  it('adds beside whatever the list already held, rather than replace it', () => {
    const made = make(2, { id: 'local-2' });
    const held = heldWith({ changes: [made] });
    held.lists[0].madeKeys = { 'local-1': 'AAA-8' };

    const plan = settle(held, [made], [written('local-2', 'AAA-9')], 2000);

    expect(plan.lists[0].madeKeys).toEqual({ 'local-1': 'AAA-8', 'local-2': 'AAA-9' });
  });

  it('rewrites every waiting and aside change that named its id, in every field that can name one', () => {
    const made = make(1, { id: 'local-1' });
    const waitingEdit = edit(2, { todo: 'local-1' });
    const waitingPlace = place(3, { todo: 'AAA-2', above: ['local-1'], below: [] });
    const waitingState = state(4, { todo: 'AAA-1', afterKey: 'local-1' });
    const waitingToday = today(5, { after: 'local-1' });
    const asideRow: Aside = {
      id: 'aside-1',
      seq: 6,
      change: comment(6, { todo: 'local-1' }),
      why: { kind: 'refused', reason: 'anything' },
      at: 500,
    };
    const held = heldWith({
      changes: [made, waitingEdit, waitingPlace, waitingState, waitingToday],
      aside: [asideRow],
    });

    const plan = settle(held, [made], [written('local-1', 'AAA-9')], 2000);

    const rewritten = new Map(plan.changes.map((c) => [c.seq, c]));
    expect(rewritten.get(2)).toMatchObject({ todo: 'AAA-9' });
    expect(rewritten.get(3)).toMatchObject({ above: ['AAA-9'] });
    expect(rewritten.get(4)).toMatchObject({ afterKey: 'AAA-9' });
    expect(rewritten.get(5)).toMatchObject({ after: 'AAA-9' });
    expect(plan.aside.find((a) => a.id === 'aside-1')?.change).toMatchObject({ todo: 'AAA-9' });
  });
});

describe('a filed ticket', () => {
  it('appends the ticket to the todo, still waiting on it, not filing, with no column until the next refresh', () => {
    const change = file(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('id-1', 'HA-42')], 2000);

    const row = plan.lists[0].full.open.find((t) => t.key === 'AAA-1')!;
    expect(row.tickets.at(-1)).toEqual({ key: 'HA-42', title: 'First', column: '', landed: false, waits: true, linked: true });
    expect(row.tickets.slice(0, -1)).toEqual(held.lists[0].full.open.find((t) => t.key === 'AAA-1')!.tickets);
    expect(row).not.toHaveProperty('filing');
    expect(row.needsTicket).toBe(false);
  });

  it.each([
    ['written', { id: 'id-1', outcome: 'written', key: 'HA-42' }],
    ['already_written', { id: 'id-1', outcome: 'already_written', key: 'HA-42' }],
  ])('shows the ticket under the title it was filed with where the answer is %s', (_, result) => {
    const change = file(1, { title: 'Mend the gate' });
    const plan = settle(heldWith({ changes: [change] }), [change], [result], 2000);

    const row = plan.lists[0].full.open.find((t) => t.key === 'AAA-1')!;
    expect(row.tickets.at(-1)).toEqual({ key: 'HA-42', title: 'Mend the gate', column: '', landed: false, waits: true, linked: true });
    expect(row).not.toHaveProperty('filing');
    expect(isWaiting(row)).toBe(true);
  });

  it('leaves the todo as it was where Hatch refuses the change', () => {
    const change = file(1, { title: 'Mend the gate' });
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [refused('id-1', 'No such project.')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.lists).toEqual([]);
    expect(plan.aside[0]).toMatchObject({ why: { kind: 'refused', reason: 'No such project.' } });
  });

  it('does not append a ticket the todo already names', () => {
    const change = file(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('id-1', 'HA-1')], 2000);

    const row = plan.lists[0].full.open.find((t) => t.key === 'AAA-1')!;
    expect(row.tickets.filter((ticket) => ticket.key === 'HA-1')).toHaveLength(1);
  });
});

describe('a clash', () => {
  it('writes the fields not held, and asides the change trimmed to the held fields', () => {
    const change = edit(1, { fields: { title: { was: 'First', to: 'Renamed' }, dueAt: { was: null, to: '2026-12-24' } } });
    const held = heldWith({ changes: [change] });
    const heldField = { field: 'title', sent: 'Renamed', now: 'Someone else', by: 'Theo', at: '2026-12-05T00:00:00Z' };

    const plan = settle(held, [change], [{ id: 'id-1', outcome: 'clash', held: [heldField] }], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.lists[0].full.open[0].title).toBe('First');
    expect(plan.lists[0].full.open[0].dueAt).toBe('2026-12-24');
    expect(plan.aside).toHaveLength(1);
    expect(plan.aside[0]).toMatchObject({
      id: 'id-1',
      why: { kind: 'clash', held: [heldField] },
      change: { kind: 'edit', fields: { title: { was: 'First', to: 'Renamed' } } },
    });
    expect(plan.aside[0].change).not.toHaveProperty('fields.dueAt');
  });

  it('is the whole change for a state clash, and writes nothing', () => {
    const change = state(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [{ id: 'id-1', outcome: 'clash', held: [{ field: 'state', sent: 'done', now: 'dropped', by: 'Theo', at: null }] }], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.lists).toEqual([]);
    expect(plan.aside[0].change).toEqual(change);
  });
});

describe('a hand-off clash', () => {
  it('is the whole change, and writes nothing of the hand-off', () => {
    const change: QueuedChange = {
      seq: 1,
      id: 'id-1',
      madeAt: 1000,
      list: 'AAA',
      kind: 'handoff',
      todo: 'AAA-1',
      to: { kind: 'person', id: 'p2' },
      note: 'over to you',
      was: null,
    };
    const held = heldWith({ changes: [change] });
    const heldField = { field: 'assignee', sent: { to: { kind: 'person', id: 'p2' }, note: 'over to you' }, now: { kind: 'person', id: 'p3', name: 'Ada' }, by: 'Ada', at: null };

    const plan = settle(held, [change], [{ id: 'id-1', outcome: 'clash', held: [heldField] }], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.lists).toEqual([]);
    expect(plan.aside).toHaveLength(1);
    expect(plan.aside[0]).toMatchObject({ id: 'id-1', why: { kind: 'clash', held: [heldField] } });
    expect(plan.aside[0].change).toEqual(change);
  });
});

describe('a second clash on a field', () => {
  const heldTitle = (now: string) => ({ field: 'title', sent: 'Renamed', now, by: 'Theo', at: null });

  /** An earlier clash on AAA-1's title, set aside and waiting for the person. */
  const earlier = (overrides: Partial<Aside> = {}, fields: Record<string, { was?: string | null; to: string }> = { title: { was: 'First', to: 'Mine' } }): Aside => ({
    id: 'old',
    seq: 1,
    change: edit(1, { id: 'old', fields: fields as never }),
    why: { kind: 'clash', held: Object.keys(fields).map((field) => ({ field, sent: fields[field].to, now: 'Theirs', by: 'Theo', at: null })) },
    at: 500,
    ...overrides,
  });

  it('answers the first on that field: its row is deleted, and only the new one is left', () => {
    const change = edit(2, { fields: { title: { was: 'First', to: 'Mine again' } } });
    const held = heldWith({ changes: [change], aside: [earlier()] });

    const plan = settle(held, [change], [{ id: 'id-2', outcome: 'clash', held: [heldTitle('Theirs again')] }], 2000);

    expect(plan.deleteAsideIds).toEqual(['old']);
    expect(plan.aside.map((row) => row.id)).toEqual(['id-2']);
  });

  it('leaves a clash on another field alone', () => {
    const change = edit(2, { fields: { title: { was: 'First', to: 'Mine again' } } });
    const held = heldWith({ changes: [change], aside: [earlier({}, { dueAt: { was: null, to: '2026-12-24' } })] });

    const plan = settle(held, [change], [{ id: 'id-2', outcome: 'clash', held: [heldTitle('Theirs again')] }], 2000);

    expect(plan.deleteAsideIds).toEqual([]);
    expect(plan.aside.map((row) => row.id)).toEqual(['id-2']);
  });

  it('leaves a clash about another todo alone', () => {
    const change = edit(2, { fields: { title: { was: 'First', to: 'Mine again' } } });
    const other = earlier({ change: edit(1, { id: 'old', todo: 'AAA-2', fields: { title: { was: 'Second', to: 'Mine' } } }) });
    const held = heldWith({ changes: [change], aside: [other] });

    const plan = settle(held, [change], [{ id: 'id-2', outcome: 'clash', held: [heldTitle('Theirs again')] }], 2000);

    expect(plan.deleteAsideIds).toEqual([]);
  });

  it('keeps the other field of a two-field row, put back without the one answered', () => {
    const change = edit(2, { fields: { title: { was: 'First', to: 'Mine again' } } });
    const held = heldWith({
      changes: [change],
      aside: [earlier({}, { title: { was: 'First', to: 'Mine' }, dueAt: { was: null, to: '2026-12-24' } })],
    });

    const plan = settle(held, [change], [{ id: 'id-2', outcome: 'clash', held: [heldTitle('Theirs again')] }], 2000);

    expect(plan.deleteAsideIds).toEqual([]);
    const old = plan.aside.find((row) => row.id === 'old')!;
    expect(old.why).toMatchObject({ kind: 'clash', held: [{ field: 'dueAt' }] });
    expect(Object.keys((old.change as Extract<QueuedChange, { kind: 'edit' }>).fields)).toEqual(['dueAt']);
  });

  it('folds a clash staged earlier in the same batch', () => {
    const first = edit(1, { fields: { title: { was: 'First', to: 'One' } } });
    const second = edit(2, { fields: { title: { was: 'First', to: 'Two' } } });
    const held = heldWith({ changes: [first, second] });

    const plan = settle(
      held,
      [first, second],
      [
        { id: 'id-1', outcome: 'clash', held: [heldTitle('Theirs')] },
        { id: 'id-2', outcome: 'clash', held: [heldTitle('Theirs')] },
      ],
      2000,
    );

    expect(plan.aside.map((row) => row.id)).toEqual(['id-2']);
    expect(plan.deleteAsideIds).toEqual(['id-1']);
  });

  it('is never folded into by a pick answered clash, which is about no todo', () => {
    const pick: QueuedChange = { seq: 2, id: 'pick-1', madeAt: 1500, list: '', kind: 'pick', change: 'old', field: 'title', keep: 'mine' };
    const held = heldWith({ changes: [pick], aside: [earlier()] });

    const plan = settle(held, [pick], [{ id: 'pick-1', outcome: 'clash', held: [heldTitle('Newer')] }], 2000);

    expect(plan.deleteAsideIds).toEqual([]);
    expect(plan.aside).toEqual([expect.objectContaining({ id: 'pick-1', change: pick })]);
    expect(plan.lists).toEqual([]);
  });
});

describe('a refused change', () => {
  it('leaves the queue and is aside with the reason', () => {
    const change = comment(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [refused('id-1', 'the todo is gone')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.aside).toEqual([{ id: 'id-1', seq: 1, change, why: { kind: 'refused', reason: 'the todo is gone' }, at: 2000 }]);
  });

  it('for a refused make, asides every change naming its id as the todo it is about, or a today after it', () => {
    const made = make(1, { id: 'local-1' });
    const dependentEdit = edit(2, { todo: 'local-1' });
    const dependentToday = today(3, { after: 'local-1' });
    const unrelated = comment(4, { todo: 'AAA-1' });
    const held = heldWith({ changes: [made, dependentEdit, dependentToday, unrelated] });

    const plan = settle(held, [made], [refused('local-1', 'that could not be made')], 2000);

    expect(plan.deleteSeqs.sort()).toEqual([1, 2, 3]);
    expect(plan.aside.find((a) => a.id === 'local-1')).toMatchObject({ why: { kind: 'refused', reason: 'that could not be made' } });
    expect(plan.aside.find((a) => a.id === 'id-2')).toMatchObject({ why: { kind: 'refused', reason: NEVER_MADE } });
    expect(plan.aside.find((a) => a.id === 'id-3')).toMatchObject({ why: { kind: 'refused', reason: NEVER_MADE } });
  });

  it('leaves a change that only names the refused make as a neighbour, in the queue, as sent', () => {
    const made = make(1, { id: 'local-1' });
    const neighbourPlace = place(2, { todo: 'AAA-2', above: ['local-1'], below: [] });
    const neighbourState = state(3, { todo: 'AAA-1', afterKey: 'local-1' });
    const held = heldWith({ changes: [made, neighbourPlace, neighbourState] });

    const plan = settle(held, [made], [refused('local-1', 'that could not be made')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.aside).toHaveLength(1);
  });
});

describe('a cut-off batch', () => {
  it('stops at a missing result, leaving it and everything after as it was', () => {
    const first = edit(1);
    const second = comment(2);
    const held = heldWith({ changes: [first, second] });

    const plan = settle(held, [first, second], [written('id-1')], 2000);

    expect(plan.deleteSeqs).toEqual([1]);
    expect(plan.changes).toEqual([]);
  });

  it('stops at an outcome it does not know', () => {
    const first = edit(1);
    const held = heldWith({ changes: [first] });

    const plan = settle(held, [first], [{ id: 'id-1', outcome: 'mysterious' }], 2000);

    expect(plan.deleteSeqs).toEqual([]);
  });
});

describe('a written wait', () => {
  const wait = (seq: number): QueuedChange => ({ seq, id: `id-${seq}`, madeAt: 1000, list: 'AAA', kind: 'wait', todo: 'AAA-1', ticket: 'HA-9', shown: { title: 'Mend the gate', column: 'To Do' } });

  it('lands in the stored copy, with the ticket the screen showed', () => {
    const change = wait(1);
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('id-1')], 2000);

    const row = plan.lists[0].full.open.find((t) => t.key === 'AAA-1')!;
    expect(row.tickets.at(-1)).toEqual({ key: 'HA-9', title: 'Mend the gate', column: 'To Do', landed: false, waits: true, linked: false });
    expect(plan.deleteSeqs).toEqual([1]);
  });

  it('clears the mark of a key named with no signal, once Hatch takes the wait', () => {
    const change: QueuedChange = { seq: 1, id: 'id-1', madeAt: 1000, list: 'AAA', kind: 'wait', todo: 'AAA-1', ticket: 'HA-9' };
    const held = heldWith({ changes: [change] });

    const plan = settle(held, [change], [written('id-1')], 2000);

    const row = plan.lists[0].full.open.find((t) => t.key === 'AAA-1')!;
    expect(row.tickets.at(-1)).toEqual({ key: 'HA-9', title: '', column: '', landed: false, waits: true, linked: false });
    expect(row.tickets.at(-1)).not.toHaveProperty('unchecked');
  });
});

describe('a split', () => {
  const split = (seq: number, from: string, overrides: Partial<Extract<QueuedChange, { kind: 'make' }>> = {}): QueuedChange =>
    make(seq, { fields: { title: 'Second', splitFromKey: from }, ...overrides });

  it('has its first’s id rewritten to the key once the first’s own make is answered', () => {
    const first = make(1, { id: 'local-1' });
    const second = split(2, 'local-1', { id: 'local-2' });
    const held = heldWith({ changes: [first, second] });

    const plan = settle(held, [first], [written('local-1', 'AAA-9')], 2000);

    expect(plan.changes.find((c) => c.seq === 2)).toMatchObject({ kind: 'make', fields: { title: 'Second', splitFromKey: 'AAA-9' } });
  });

  it('is set aside as never made, with its own dependents, where the first’s make is refused', () => {
    const first = make(1, { id: 'local-1' });
    const second = split(2, 'local-1', { id: 'local-2' });
    const dependent = edit(3, { todo: 'local-2' });
    const held = heldWith({ changes: [first, second, dependent] });

    const plan = settle(held, [first], [refused('local-1', 'that could not be made')], 2000);

    expect([...plan.deleteSeqs].sort()).toEqual([1, 2, 3]);
    expect(plan.aside.find((a) => a.id === 'local-2')).toMatchObject({ why: { kind: 'refused', reason: NEVER_MADE } });
    expect(plan.aside.find((a) => a.id === 'id-3')).toMatchObject({ why: { kind: 'refused', reason: NEVER_MADE } });
  });
});
