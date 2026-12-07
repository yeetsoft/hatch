import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it, vi } from 'vitest';
import { dropField, idsNamed, namesAsOwn, renamed, todoOf, whatOf, withoutField, type Aside, type ChangeInput, type QueuedChange, type What } from './changes';
import { createKeep, type Keep, type KeepChannel } from './keep';
import type { Locks } from './send';
import { createHatch, fakeSession } from './testKit';
import { newId } from './uuid';

const AT = Date.UTC(2026, 11, 5, 9, 14);

const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

/**
 * This file is about the queue and the overlay, not about sending it: the lock
 * is always somebody else's, so `change()`'s own kick of the sender never
 * reaches the network, and every change here waits exactly as it did before
 * there was a sender to kick.
 */
const NO_LOCKS: Locks = {
  request: (async (_name: string, _options: unknown, callback: (lock: null) => unknown) => callback(null)) as Locks['request'],
};

/** The line between windows, as `BroadcastChannel` has it: what one posts, every other one hears. */
/** The clock of the five seconds to undo a hand-off, wound by hand. */
function manualTimers() {
  const pending = new Map<number, () => void>();
  let next = 0;
  return {
    setTimeout: (run: () => void) => {
      pending.set(++next, run);
      return next;
    },
    clearTimeout: (handle: unknown) => void pending.delete(handle as number),
    /** Runs every timer that is waiting, as the five seconds going by. */
    fire: () => {
      const runs = [...pending.values()];
      pending.clear();
      runs.forEach((run) => run());
    },
    waiting: () => pending.size,
  };
}

function aLine() {
  const ends: { listeners: (() => void)[] }[] = [];
  return (): KeepChannel => {
    const own = { listeners: [] as (() => void)[] };
    ends.push(own);
    return {
      addEventListener: (_, listener) => void own.listeners.push(listener),
      postMessage: () => ends.filter((end) => end !== own).forEach((end) => end.listeners.forEach((listener) => listener())),
    };
  };
}

/** A phone that has kept list AAA (First, Second, and one long done) and list BBB (Third). */
async function setup() {
  const hatch = createHatch();
  const factory = new IDBFactory();
  const clock = { at: AT };
  const channel = aLine();
  const timers = manualTimers();
  let made = 0;
  const open = () =>
    createKeep({
      fetch: hatch.fetch,
      indexedDB: factory,
      session: fakeSession(),
      now: () => new Date(clock.at),
      newId: () => id(++made),
      channel,
      locks: NO_LOCKS,
      timers,
    });
  const keep = open();
  hatch.hold('AAA', 'a1', ['First', 'Second']);
  hatch.hold('BBB', 'b1', ['Third']);
  await keep.refresh();
  hatch.calls.length = 0;
  return { hatch, factory, clock, keep, open, timers };
}

const list = async (keep: Keep, key = 'AAA') => (await keep.shownList(key))!.full;

const shown = async (keep: Keep, key: string) => {
  const every = (await keep.shownLists()).flatMap((row) => [...row.full.open, ...row.full.closed]);
  return every.find((todo) => todo.key === key)!;
};

const titles = async (keep: Keep, key = 'AAA') => (await list(keep, key)).open.map((todo) => todo.title);

describe('each kind of change', () => {
  const kinds: [string, ChangeInput, string, What, (keep: Keep) => Promise<unknown>, unknown][] = [
    ['a new todo', { kind: 'make', list: 'AAA', fields: { title: 'New' } }, id(1), 'added', (keep) => titles(keep), ['First', 'Second', 'New']],
    ['a new title', { kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Renamed' } } }, 'AAA-1', 'renamed', (keep) => titles(keep), ['Renamed', 'Second']],
    [
      'a due date',
      { kind: 'edit', todo: 'AAA-1', fields: { dueAt: { to: '2026-12-24' } } },
      'AAA-1',
      'edited',
      async (keep) => (await shown(keep, 'AAA-1')).dueAt,
      '2026-12-24',
    ],
    [
      'who asked and where from',
      { kind: 'edit', todo: 'AAA-1', fields: { askedBy: { to: { name: 'Ada' } }, source: { to: { kind: 'email', quote: 'please' } } } },
      'AAA-1',
      'edited',
      async (keep) => {
        const todo = await shown(keep, 'AAA-1');
        return [todo.askedBy, todo.source];
      },
      [{ name: 'Ada', personId: null }, { kind: 'email', quote: 'please', link: null, name: null }],
    ],
    [
      'done',
      { kind: 'state', todo: 'AAA-1', state: 'done' },
      'AAA-1',
      'done',
      async (keep) => (await list(keep)).closed.map((todo) => [todo.title, todo.state, todo.closedAt]),
      [
        ['First', 'done', '2026-12-05T09:14:00.000Z'],
        ['Done long ago', 'done', null],
      ],
    ],
    [
      'dropped',
      { kind: 'state', todo: 'AAA-1', state: 'dropped' },
      'AAA-1',
      'dropped',
      async (keep) => {
        const todo = await shown(keep, 'AAA-1');
        return [todo.state, todo.closedAt, await titles(keep)];
      },
      ['dropped', new Date(AT).toISOString(), ['Second']],
    ],
    ['open again', { kind: 'state', todo: 'AAA-99', state: 'open' }, 'AAA-99', 'reopened', (keep) => titles(keep), ['Done long ago', 'First', 'Second']],
    [
      'a comment',
      { kind: 'comment', todo: 'AAA-1', body: 'on it' },
      'AAA-1',
      'commented',
      async (keep) => (await shown(keep, 'AAA-1')).comments.at(-1),
      { id: -1, author: 'Mary', body: 'on it', kind: '', createdAt: '2026-12-05T09:14:00.000Z' },
    ],
    ['a place in the rank', { kind: 'place', todo: 'AAA-2', above: [], below: ['AAA-1'] }, 'AAA-2', 'moved', (keep) => titles(keep), ['Second', 'First']],
    [
      'filing a ticket',
      { kind: 'file', todo: 'AAA-1', project: 'HA', type: 'story' },
      'AAA-1',
      'filed',
      async (keep) => (await shown(keep, 'AAA-1')).filing,
      { project: 'HA', type: 'story' },
    ],
    [
      'a stretch of time',
      { kind: 'time', todo: 'AAA-1', startedAt: '2026-12-05T09:00:00.000Z', ranSeconds: 600 },
      'AAA-1',
      'timed',
      async (keep) => (await shown(keep, 'AAA-1')).countedSeconds,
      600,
    ],
  ];

  it.each(kinds)('shows %s at once, and says it waits', async (_, input, todo, what, look, expected) => {
    const { hatch, keep } = await setup();
    const heard = vi.fn();
    keep.subscribe(heard);
    const before = keep.version();

    await keep.change(input);

    expect(await look(keep)).toEqual(expected);
    expect(await keep.waitingOn(todo)).toEqual({ count: 1, latest: { what, at: AT } });
    expect(await keep.waitingCount()).toBe(1);
    expect(heard).toHaveBeenCalledTimes(1);
    expect(keep.version()).toBeGreaterThan(before);
    // Nothing is sent.
    expect(hatch.calls).toEqual([]);
  });

  it('shows a move of the today line at once, and counts it for no todo', async () => {
    const { keep } = await setup();

    await keep.change({ kind: 'today', list: 'AAA', after: 'AAA-1' });

    expect((await list(keep)).todayAfterKey).toBe('AAA-1');
    expect(await keep.waitingCount()).toBe(1);
    expect(await keep.waitingOn('AAA-1')).toEqual({ count: 0, latest: null });

    await keep.change({ kind: 'today', list: 'AAA', after: '' });
    expect((await list(keep)).todayAfterKey).toBeNull();
  });

  it('leaves Hatch’s own answer as it was', async () => {
    const { keep } = await setup();

    await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Renamed' } } });

    expect((await keep.readList('AAA'))!.full.open[0].title).toBe('First');
  });

  it('takes a comment on a todo made here, by the id of its make, and queues it against that id', async () => {
    const { keep } = await setup();
    await keep.change({ kind: 'make', list: 'AAA', fields: { title: 'New' } });

    await keep.change({ kind: 'comment', todo: id(1), body: 'on the new one' });

    expect((await shown(keep, id(1))).comments.at(-1)).toMatchObject({ body: 'on the new one' });
    expect(await keep.waitingOn(id(1))).toEqual({ count: 2, latest: { what: 'commented', at: AT } });
  });
});

describe('a change as it is kept', () => {
  it('has an id made here, the time on the phone’s clock, its list, and what each field held', async () => {
    const { keep, clock } = await setup();
    clock.at += 5000;

    const change = await keep.change({
      kind: 'edit',
      todo: 'AAA-1',
      fields: { title: { to: 'Renamed' }, dueAt: { to: '2026-12-24' }, askedBy: { to: {} }, source: { to: { kind: 'slack' } } },
    });

    expect(change).toEqual({
      seq: 1,
      id: id(1),
      madeAt: AT + 5000,
      list: 'AAA',
      kind: 'edit',
      todo: 'AAA-1',
      fields: {
        title: { was: 'First', to: 'Renamed' },
        dueAt: { was: null, to: '2026-12-24' },
        askedBy: { was: { name: 'Theo', personId: null }, to: {} },
        source: { was: null, to: { kind: 'slack' } },
      },
    });
    expect(await keep.readChanges()).toEqual([change]);
  });

  it('keeps the needs-a-ticket flag as `{ to }` with no `was`, since it is never a clash', async () => {
    const { keep } = await setup();

    const change = await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { needsTicket: { to: true } } });

    expect(change).toMatchObject({ kind: 'edit', fields: { needsTicket: { to: true } } });
    expect('kind' in change && change.kind === 'edit' && change.fields.needsTicket).toEqual({ to: true });
  });

  it('says nothing of what the notes or the specification held, since the phone does not have them', async () => {
    const { keep } = await setup();

    const change = await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { description: { to: 'Notes' }, specification: { to: 'Brief' } } });

    expect(change).toMatchObject({ fields: { description: { to: 'Notes' }, specification: { to: 'Brief' } } });
    expect(change.kind === 'edit' && Object.values(change.fields).some((field) => 'was' in field)).toBe(false);
    expect(await keep.waitingOn('AAA-1')).toEqual({ count: 1, latest: { what: 'edited', at: AT } });
  });

  it('says what state a todo was in', async () => {
    const { keep } = await setup();

    expect(await keep.change({ kind: 'state', todo: 'AAA-1', state: 'done' })).toMatchObject({ was: 'open', state: 'done' });
    expect(await keep.change({ kind: 'state', todo: 'AAA-1', state: 'open' })).toMatchObject({ was: 'done', state: 'open' });
  });

  it('keeps the nearest five on each side of a place', async () => {
    const { keep } = await setup();
    const seven = ['a', 'b', 'c', 'd', 'e', 'f', 'g'];

    const change = await keep.change({ kind: 'place', todo: 'AAA-1', above: seven, below: seven });

    expect(change).toMatchObject({ above: seven.slice(0, 5), below: seven.slice(0, 5) });
  });

  it.each<[string, ChangeInput]>([
    ['a todo it does not hold', { kind: 'comment', todo: 'AAA-404', body: 'hello' }],
    ['a list it does not hold, for a new todo', { kind: 'make', list: 'ZZZ', fields: { title: 'New' } }],
    ['a list it does not hold, for the today line', { kind: 'today', list: 'ZZZ', after: '' }],
    ['a today line under another list’s todo', { kind: 'today', list: 'AAA', after: 'BBB-1' }],
  ])('is refused for %s, and nothing is saved', async (_, input) => {
    const { keep } = await setup();
    const heard = vi.fn();
    keep.subscribe(heard);

    await expect(keep.change(input)).rejects.toThrow(/The phone holds no/);

    expect(await keep.waitingCount()).toBe(0);
    expect(heard).not.toHaveBeenCalled();
  });

  it('is numbered in the order made, and counted across lists', async () => {
    const { keep, clock } = await setup();

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    clock.at += 1000;
    await keep.change({ kind: 'comment', todo: 'BBB-1', body: 'two' });
    clock.at += 1000;
    await keep.change({ kind: 'state', todo: 'AAA-1', state: 'done' });

    expect((await keep.readChanges()).map((change) => [change.seq, change.list])).toEqual([
      [1, 'AAA'],
      [2, 'BBB'],
      [3, 'AAA'],
    ]);
    expect(await keep.waitingCount()).toBe(3);
    expect(await keep.waitingOn('AAA-1')).toEqual({ count: 2, latest: { what: 'done', at: AT + 2000 } });
  });
});

describe('two changes to one field', () => {
  it('show the later, and the second saw what the first set', async () => {
    const { keep } = await setup();

    await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Once' } } });
    const second = await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Twice' } } });

    expect(await titles(keep)).toEqual(['Twice', 'Second']);
    expect(second).toMatchObject({ fields: { title: { was: 'Once', to: 'Twice' } } });
  });

  it('are judged one after the other even when neither is waited for', async () => {
    const { keep } = await setup();

    const [, second] = await Promise.all([
      keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Once' } } }),
      keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Twice' } } }),
    ]);

    expect(second).toMatchObject({ fields: { title: { was: 'Once', to: 'Twice' } } });
  });
});

describe('a todo made on the phone', () => {
  it('is listed under its id with no key, and takes later changes by it', async () => {
    const { keep } = await setup();
    const made = await keep.change({
      kind: 'make',
      list: 'AAA',
      fields: { title: 'New', assignee: { kind: 'person', id: 'p1' }, askedBy: { personId: 'p1' } },
    });

    expect(await shown(keep, made.id)).toMatchObject({
      key: made.id,
      title: 'New',
      state: 'open',
      inInbox: true,
      madeHere: true,
      assignee: { kind: 'person', id: 'p1', name: 'Mary' },
      askedBy: { name: 'Mary', personId: 'p1' },
      createdAt: '2026-12-05T09:14:00.000Z',
    });

    const edit = await keep.change({ kind: 'edit', todo: made.id, fields: { title: { to: 'Newer' } } });
    await keep.change({ kind: 'comment', todo: made.id, body: 'soon' });
    await keep.change({ kind: 'place', todo: made.id, above: [], below: ['AAA-1'] });
    await keep.change({ kind: 'today', list: 'AAA', after: made.id });

    expect(await titles(keep)).toEqual(['Newer', 'First', 'Second']);
    expect((await list(keep)).todayAfterKey).toBe(made.id);
    expect(await shown(keep, made.id)).toMatchObject({ inInbox: false, comments: [{ body: 'soon' }] });

    const done = await keep.change({ kind: 'state', todo: made.id, state: 'done' });
    expect((await shown(keep, made.id)).state).toBe('done');

    // Hatch holds nothing of it yet, so nothing says what it held.
    expect(edit.kind === 'edit' && edit.fields.title).toEqual({ to: 'Newer' });
    expect(done).not.toHaveProperty('was');
    expect(await keep.waitingOn(made.id)).toEqual({ count: 5, latest: { what: 'done', at: AT } });
  });
});

describe('a refresh while changes wait', () => {
  it('replaces Hatch’s answer, and lays what waits over the new one', async () => {
    const { hatch, keep } = await setup();
    await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Mine' } } });
    await keep.change({ kind: 'make', list: 'AAA', fields: { title: 'New' } });
    await keep.change({ kind: 'state', todo: 'AAA-2', state: 'done' });
    const waiting = await keep.readChanges();

    hatch.hold('AAA', 'a2', ['Theirs', 'Second, renamed', 'Another']);
    expect(await keep.refresh()).toBeNull();

    expect((await keep.readList('AAA'))!.full.open.map((todo) => todo.title)).toEqual(['Theirs', 'Second, renamed', 'Another']);
    expect(await titles(keep)).toEqual(['Mine', 'Another', 'New']);
    expect((await list(keep)).closed[0]).toMatchObject({ title: 'Second, renamed', state: 'done' });
    expect(await keep.readChanges()).toEqual(waiting);
  });

  it('keeps a change whose todo has gone, shows nothing of it, and breaks nothing', async () => {
    const { hatch, keep } = await setup();
    await keep.change({ kind: 'comment', todo: 'AAA-2', body: 'late' });

    hatch.hold('AAA', 'a2', ['First']);
    await keep.refresh();

    expect(await titles(keep)).toEqual(['First']);
    expect(await keep.waitingCount()).toBe(1);
  });
});

describe('after Peck is closed', () => {
  it('has every change, in order, and shows the same', async () => {
    const { factory, keep } = await setup();
    await keep.change({ kind: 'make', list: 'AAA', fields: { title: 'New' } });
    await keep.change({ kind: 'edit', todo: id(1), fields: { title: { to: 'Newer' } } });
    await keep.change({ kind: 'state', todo: 'BBB-1', state: 'dropped' });
    const queue = await keep.readChanges();
    const lists = await keep.shownLists();

    const offline = vi.fn(() => Promise.reject(new TypeError('offline')));
    const later = createKeep({ fetch: offline, indexedDB: factory, session: fakeSession(), now: () => new Date(AT + 1000) });

    expect(await later.readChanges()).toEqual(queue);
    expect(await later.shownLists()).toEqual(lists);
    expect(queue.map((change) => change.kind)).toEqual(['make', 'edit', 'state']);
  });
});

describe('two windows on one phone', () => {
  it('tells the other of a change, which then reads it', async () => {
    const { keep, open } = await setup();
    const other = open();
    const heard = vi.fn();
    const own = vi.fn();
    other.subscribe(heard);
    keep.subscribe(own);
    const before = other.version();

    await keep.change({ kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Renamed' } } });

    expect(heard).toHaveBeenCalledTimes(1);
    expect(own).toHaveBeenCalledTimes(1);
    expect(other.version()).toBeGreaterThan(before);
    expect(await titles(other)).toEqual(['Renamed', 'Second']);
  });

  it('works where the browser has no line between windows', async () => {
    const { factory, hatch } = await setup();
    const alone = createKeep({
      fetch: hatch.fetch,
      indexedDB: factory,
      session: fakeSession(),
      now: () => new Date(AT),
      channel: () => undefined,
      locks: NO_LOCKS,
    });

    await alone.change({ kind: 'comment', todo: 'AAA-1', body: 'hello' });

    expect(await alone.waitingCount()).toBe(1);
  });
});

describe('dropField', () => {
  const base = { madeAt: 1, list: 'AAA' };
  const edit = (seq: number, todo: string, fields: object): QueuedChange => ({ ...base, seq, id: `e${seq}`, kind: 'edit', todo, fields }) as QueuedChange;
  const state = (seq: number, todo: string): QueuedChange => ({ ...base, seq, id: `s${seq}`, kind: 'state', todo, state: 'done' });

  it('takes the field out of an edit, and the edit whole where it was the only one', () => {
    const queue = [edit(1, 'AAA-1', { title: { to: 'a' } }), edit(2, 'AAA-1', { title: { to: 'b' }, dueAt: { to: '2026-12-24' } })];

    const dropped = dropField(queue, 'AAA-1', 'title');

    expect(dropped.removedSeqs).toEqual([1]);
    expect(dropped.changes).toEqual([edit(2, 'AAA-1', { dueAt: { to: '2026-12-24' } })]);
  });

  it('takes a state out only for the state field', () => {
    const queue = [state(1, 'AAA-1'), edit(2, 'AAA-1', { title: { to: 'a' } })];

    expect(dropField(queue, 'AAA-1', 'state')).toEqual({ changes: [], removedSeqs: [1] });
    expect(dropField(queue, 'AAA-1', 'dueAt')).toEqual({ changes: [], removedSeqs: [] });
  });

  it('leaves another todo, a comment and a pick alone', () => {
    const queue: QueuedChange[] = [
      edit(1, 'AAA-2', { title: { to: 'a' } }),
      { ...base, seq: 2, id: 'c', kind: 'comment', todo: 'AAA-1', body: 'hi' },
      { ...base, seq: 3, id: 'p', kind: 'pick', change: 'x', field: 'title', keep: 'mine' },
    ];

    expect(dropField(queue, 'AAA-1', 'title')).toEqual({ changes: [], removedSeqs: [] });
  });
});

describe('withoutField', () => {
  const edit = { seq: 1, id: 'c1', madeAt: 1, list: 'AAA', kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'a' }, dueAt: { to: 'b' } } } as QueuedChange;
  const held = (field: string) => ({ field, sent: 'a', now: 'b', by: null, at: null });
  const row = (change: QueuedChange, ...fields: string[]): Aside => ({ id: 'c1', seq: 1, change, why: { kind: 'clash', held: fields.map(held) }, at: 1 });

  it('takes the field out of what was held and out of the change', () => {
    const left = withoutField(row(edit, 'title', 'dueAt'), 'title')!;

    expect(left.why).toEqual({ kind: 'clash', held: [held('dueAt')] });
    expect(left.change).toMatchObject({ fields: { dueAt: { to: 'b' } } });
    expect(left.change).not.toHaveProperty('fields.title');
  });

  it('is null where no held field is left', () => {
    expect(withoutField(row(edit, 'title'), 'title')).toBeNull();
  });

  it('is null for a state, which holds nothing else', () => {
    const state: QueuedChange = { seq: 1, id: 'c1', madeAt: 1, list: 'AAA', kind: 'state', todo: 'AAA-1', state: 'done' };

    expect(withoutField(row(state, 'state', 'title'), 'state')).toBeNull();
  });

  it('is null for a refused row', () => {
    expect(withoutField({ id: 'c1', seq: 1, change: edit, why: { kind: 'refused', reason: 'no' }, at: 1 }, 'title')).toBeNull();
  });
});

describe('an id made on the phone', () => {
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

  it('is a UUID, also where the page is not served securely', () => {
    expect(newId()).toMatch(uuid);

    const real = globalThis.crypto;
    vi.stubGlobal('crypto', { getRandomValues: real.getRandomValues.bind(real) });
    try {
      expect(newId()).toMatch(uuid);
      expect(newId()).not.toBe(newId());
    } finally {
      vi.unstubAllGlobals();
    }
  });
});

describe('a hand-off', () => {
  const handoff = (overrides: Partial<Extract<QueuedChange, { kind: 'handoff' }>> = {}): QueuedChange => ({
    seq: 1,
    id: 'h1',
    madeAt: 1,
    list: 'AAA',
    kind: 'handoff',
    todo: 'AAA-1',
    to: { kind: 'person', id: 'p2' },
    ...overrides,
  });

  it('is the todo it is about, handed off', () => {
    expect(whatOf(handoff() as Extract<QueuedChange, { kind: 'handoff' }>)).toBe('handedOff');
  });

  it('has a made id rewritten to the key Hatch gave, wherever it names it', () => {
    expect(renamed(handoff({ todo: id(1) }), id(1), 'AAA-7')).toEqual(handoff({ todo: 'AAA-7' }));
    expect(renamed(handoff(), id(1), 'AAA-7')).toEqual(handoff());
  });

  it('is left alone by taking either side of another field of its todo', () => {
    expect(dropField([handoff()], 'AAA-1', 'title')).toEqual({ changes: [], removedSeqs: [] });
    expect(dropField([handoff()], 'AAA-1', 'assignee')).toEqual({ changes: [], removedSeqs: [] });
    const row: Aside = { id: 'h1', seq: 1, change: handoff(), why: { kind: 'clash', held: [{ field: 'assignee', sent: {}, now: null, by: null, at: null }] }, at: 1 };
    expect(withoutField(row, 'assignee')).toBeNull();
  });

  describe('as a screen makes one', () => {
    /** Theo is in list AAA, and Mary has its first todo, as Hatch last said. */
    async function aTodoMaryHas() {
      const phone = await setup();
      const aaa = phone.hatch.state.fulls.get('AAA')!;
      phone.hatch.state.fulls.set('AAA', {
        ...aaa,
        mark: 'a2',
        members: [...aaa.members, { personId: 'p2', name: 'Theo', role: 'member' }],
        open: aaa.open.map((one, index) => (index === 0 ? { ...one, assignee: { kind: 'person', id: 'p1', name: 'Mary' } } : one)),
      });
      await phone.keep.refresh();
      phone.hatch.calls.length = 0;
      return phone;
    }

    const toTheo = { kind: 'handoff', todo: 'AAA-1', to: { kind: 'person', id: 'p2' }, note: 'over to you' } as const;

    it('shows at once, and queues nothing while it can be undone', async () => {
      const { keep, hatch } = await aTodoMaryHas();
      const heard = vi.fn();
      keep.subscribe(heard);

      await keep.handoff.hold(toTheo);

      expect(await shown(keep, 'AAA-1')).toMatchObject({
        assignee: { kind: 'person', id: 'p2', name: 'Theo' },
        inInbox: true,
        given: { by: { name: 'Mary' }, commentId: expect.any(Number) },
      });
      expect((await shown(keep, 'AAA-1')).comments.at(-1)).toMatchObject({ body: 'over to you' });
      expect(await keep.readChanges()).toEqual([]);
      expect(await keep.waitingCount()).toBe(0);
      expect(heard).toHaveBeenCalled();
      expect(hatch.calls).toEqual([]);
    });

    it('is taken back by Undo, and nothing is queued, now or when the five seconds would have gone', async () => {
      const { keep, timers } = await aTodoMaryHas();
      await keep.handoff.hold(toTheo);

      expect(keep.handoff.undo()).toBe(true);
      timers.fire();

      expect((await shown(keep, 'AAA-1')).assignee).toEqual({ kind: 'person', id: 'p1', name: 'Mary' });
      expect(await keep.readChanges()).toEqual([]);
    });

    it('is queued when the five seconds are up, with who had the todo before it, and shows once', async () => {
      const { keep, timers } = await aTodoMaryHas();
      await keep.handoff.hold(toTheo);

      timers.fire();
      await vi.waitFor(async () => expect(await keep.readChanges()).toHaveLength(1));

      const [queued] = await keep.readChanges();
      expect(queued).toMatchObject({ kind: 'handoff', todo: 'AAA-1', to: { kind: 'person', id: 'p2' }, note: 'over to you', list: 'AAA' });
      // Mary had it: the hand-off's own assignee is never what it says was there.
      expect(queued).toMatchObject({ was: { kind: 'person', id: 'p1' } });
      expect(keep.handoff.current()).toBeNull();
      expect((await shown(keep, 'AAA-1')).comments.filter((one) => one.body === 'over to you')).toHaveLength(1);
      expect(await keep.waitingOn('AAA-1')).toEqual({ count: 1, latest: { what: 'handedOff', at: AT } });
    });

    it('is queued at once by a second, and by leaving', async () => {
      const { keep } = await aTodoMaryHas();
      await keep.handoff.hold(toTheo);
      await keep.handoff.hold({ ...toTheo, todo: 'AAA-2', note: 'and this' });
      await vi.waitFor(async () => expect(await keep.readChanges()).toHaveLength(1));
      expect(keep.handoff.current()).toMatchObject({ todo: 'AAA-2' });

      expect((await keep.leaving()).waiting).toBe(2);
      expect(keep.handoff.current()).toBeNull();
    });

    it('is refused for a todo the phone does not hold, and held for nobody else', async () => {
      const { keep } = await aTodoMaryHas();

      await expect(keep.handoff.hold({ ...toTheo, todo: 'AAA-404' })).rejects.toThrow('The phone holds no todo AAA-404.');
      expect(keep.handoff.current()).toBeNull();
    });

    it('shows nothing once its todo is gone, and is not what a later change reads', async () => {
      const { keep, hatch } = await aTodoMaryHas();
      await keep.handoff.hold(toTheo);
      const aaa = hatch.state.fulls.get('AAA')!;
      hatch.state.fulls.set('AAA', { ...aaa, mark: 'a3', open: aaa.open.slice(1) });
      await keep.refresh();

      expect(await list(keep)).toMatchObject({ open: [{ key: 'AAA-2' }] });
    });
  });
});

describe('saying a draft was sent', () => {
  const draft = { id: 4, author: 'mary-agent', body: 'Hi Dana', kind: 'draft', createdAt: '2026-12-05T09:00:00+00:00' };

  /** An agent's draft is on the first todo of list AAA, as Hatch last said. */
  async function aDraftOnTheFirst() {
    const phone = await setup();
    const aaa = phone.hatch.state.fulls.get('AAA')!;
    phone.hatch.state.fulls.set('AAA', {
      ...aaa,
      mark: 'a2',
      open: aaa.open.map((one, index) => (index === 0 ? { ...one, comments: [...one.comments, draft] } : one)),
    });
    await phone.keep.refresh();
    phone.hatch.calls.length = 0;
    return phone;
  }

  const sent = { kind: 'sent', todo: 'AAA-1', comment: 4 } as const;
  const theDraft = async (keep: Keep) => (await shown(keep, 'AAA-1')).comments.find((one) => one.id === 4)!;

  it('says sent at once, and queues nothing while it can be undone', async () => {
    const { keep, hatch } = await aDraftOnTheFirst();

    await keep.sent.hold(sent);

    expect(await theDraft(keep)).toMatchObject({ sentAt: new Date(AT).toISOString() });
    expect((await shown(keep, 'AAA-1')).state).toBe('open');
    expect(await keep.readChanges()).toEqual([]);
    expect(hatch.calls).toEqual([]);
  });

  it('is taken back by Undo, and nothing is queued, now or when the five seconds would have gone', async () => {
    const { keep, timers } = await aDraftOnTheFirst();
    await keep.sent.hold(sent);

    expect(keep.sent.undo()).toBe(true);
    timers.fire();

    expect(await theDraft(keep)).not.toHaveProperty('sentAt');
    expect(await keep.readChanges()).toEqual([]);
  });

  it('is queued when the five seconds are up, and says sent once', async () => {
    const { keep, timers } = await aDraftOnTheFirst();
    await keep.sent.hold(sent);

    timers.fire();
    await vi.waitFor(async () => expect(await keep.readChanges()).toHaveLength(1));

    expect((await keep.readChanges())[0]).toMatchObject({ kind: 'sent', todo: 'AAA-1', comment: 4, list: 'AAA' });
    expect(keep.sent.current()).toBeNull();
    expect(await theDraft(keep)).toMatchObject({ sentAt: new Date(AT).toISOString() });
    expect(await keep.waitingOn('AAA-1')).toEqual({ count: 1, latest: { what: 'sent', at: AT } });
  });

  it('is queued by leaving', async () => {
    const { keep } = await aDraftOnTheFirst();
    await keep.sent.hold(sent);

    expect((await keep.leaving()).waiting).toBe(1);
    expect(keep.sent.current()).toBeNull();
  });

  it('is refused for a todo the phone does not hold', async () => {
    const { keep } = await aDraftOnTheFirst();

    await expect(keep.sent.hold({ ...sent, todo: 'AAA-404' })).rejects.toThrow('The phone holds no todo AAA-404.');
    expect(keep.sent.current()).toBeNull();
  });
});

describe('a split make', () => {
  const split = (splitFromKey: string): Extract<QueuedChange, { kind: 'make' }> => ({ seq: 2, id: 'm2', madeAt: 1, list: 'AAA', kind: 'make', fields: { title: 'Second', splitFromKey } });

  it('names the todo it is split from, and no other', () => {
    expect(namesAsOwn(split('m1'), 'm1')).toBe(true);
    expect(namesAsOwn(split('m1'), 'AAA-1')).toBe(false);
    expect(namesAsOwn({ ...split('m1'), fields: { title: 'Plain' } }, 'm1')).toBe(false);
    expect(idsNamed(split('m1'))).toEqual(['m1']);
  });

  it('has the id of the first’s make rewritten to its key, and a key left alone', () => {
    expect(renamed(split('m1'), 'm1', 'AAA-7')).toEqual(split('AAA-7'));
    expect(renamed(split('AAA-1'), 'm1', 'AAA-7')).toEqual(split('AAA-1'));
  });

  it('is its own todo for what is said about it', () => {
    expect(todoOf(split('m1'))).toBe('m2');
    expect(whatOf(split('m1') as Extract<QueuedChange, { kind: 'make' }>)).toBe('added');
  });
});

describe('a clock change', () => {
  const clock = { seq: 1, id: 'k1', madeAt: 1, list: '', kind: 'clock', on: false } as QueuedChange;

  it('is about no todo, and names none', () => {
    expect(todoOf(clock)).toBeNull();
    expect(idsNamed(clock)).toEqual([]);
    expect(namesAsOwn(clock, 'AAA-1')).toBe(false);
    expect(renamed(clock, 'AAA-1', 'AAA-2')).toBe(clock);
  });

  it('is kept with no list, and leaves a todo’s list and mark alone', async () => {
    const hatch = createHatch();
    const keep = createKeep({ fetch: hatch.fetch, indexedDB: new IDBFactory(), session: fakeSession(), now: () => new Date(AT), locks: NO_LOCKS });
    hatch.hold('AAA', 'a1', ['One']);
    await keep.refresh();

    await keep.setClock(false);

    expect(await keep.readChanges()).toMatchObject([{ kind: 'clock', on: false, list: '' }]);
    expect((await keep.shownLists())[0].full.open.map((todo) => todo.title)).toEqual(['One']);
    // The strip counts it as a waiting change.
    expect((await keep.leaving()).waiting).toBe(1);
  });
});
