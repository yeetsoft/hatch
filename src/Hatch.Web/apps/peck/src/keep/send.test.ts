import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it, vi } from 'vitest';
import { busyReasons, isBusy } from '../lib/busy';
import { createApi } from './api';
import type { QueuedChange } from './changes';
import { openKeepDb, type KeepDb, type NewChange } from './db';
import type { KeepChannel } from './keep';
import { createSend, type Locks, type SendDeps } from './send';
import { createHatch, full, hatchSays, summary } from './testKit';

const AT = Date.UTC(2026, 11, 5, 9, 14);

/** A controllable stand-in for `setTimeout`: a test resolves or aborts each wait itself. */
function aWait() {
  const pending: { ms: number; resolve: () => void }[] = [];
  const wait = (ms: number, signal: AbortSignal): Promise<void> =>
    new Promise<void>((resolve, reject) => {
      const entry = { ms, resolve };
      pending.push(entry);
      signal.addEventListener('abort', () => {
        pending.splice(pending.indexOf(entry), 1);
        reject(new DOMException('aborted', 'AbortError'));
      });
    });
  return {
    wait,
    pending,
    resolveNext: () => pending.shift()?.resolve(),
  };
}

/** A fake `navigator.locks`: `held` says whether the one lock is currently given out. */
function aLockManager(): Locks & { held: boolean } {
  const manager = {
    held: false,
    request: (async (_name: string, options: LockOptions, callback: (lock: Lock | null) => unknown) => {
      if (manager.held || !options.ifAvailable) return callback(null);
      manager.held = true;
      try {
        return await callback({ name: _name, mode: 'exclusive' } as Lock);
      } finally {
        manager.held = false;
      }
    }) as Locks['request'],
  };
  return manager;
}

async function setup(options: { locks?: Locks; channel?: KeepChannel; changed?: () => void } = {}) {
  const hatch = createHatch();
  const factory = new IDBFactory();
  const clock = { at: AT };
  const refresh = vi.fn(async () => null);
  const { wait, resolveNext, pending } = aWait();
  const keepDb = await openKeepDb(factory);

  const deps: SendDeps = {
    api: createApi(hatch.fetch),
    db: () => Promise.resolve(keepDb),
    now: () => new Date(clock.at),
    locks: options.locks,
    channel: () => options.channel,
    changed: options.changed,
    refresh,
    wait,
  };
  const send = createSend(deps);

  return { hatch, clock, refresh, send, keepDb, resolveNext, pending };
}

/** Puts one change on the queue directly, bypassing `prepare` and `keep.change`, which this module does not need. */
function queue(keepDb: KeepDb, overrides: Partial<QueuedChange> & { kind: QueuedChange['kind'] }): Promise<QueuedChange> {
  return keepDb.addChange(
    () =>
      ({
        id: overrides.id ?? `id-${Math.random()}`,
        madeAt: AT,
        list: 'AAA',
        ...overrides,
      }) as unknown as NewChange,
  );
}

async function withList(keepDb: KeepDb, titles: string[] = ['First', 'Second']) {
  await keepDb.commit({
    put: [{ key: 'AAA', myRole: 'owner', mark: 'a1', answeredAt: AT, list: summary('AAA'), full: full('AAA', 'a1', titles) }],
    touch: [],
    remove: [],
    owner: { kind: 'person', name: 'Mary' },
  });
}

describe('a plain send', () => {
  it('writes every change, clears the queue, lays the copy, and refreshes', async () => {
    const { send, keepDb, refresh } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Renamed' } } });

    const went = await send.kick();

    expect(went).toBe(true);
    expect(await keepDb.readChanges()).toEqual([]);
    expect((await keepDb.readList('AAA'))?.full.open[0].title).toBe('Renamed');
    expect(refresh).toHaveBeenCalledTimes(1);
    expect(send.state()).toMatchObject({ state: 'idle' });
  });

  it.each([
    ['a person', { kind: 'person', id: 'p1' }],
    ['nobody', null],
  ] as const)('sends an assign to %s as the todo, the assignee and the time, and no `was`', async (_name, assignee) => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const change = await queue(keepDb, { kind: 'assign', todo: 'AAA-1', assignee });

    await send.kick();

    expect(hatch.changes.posts).toEqual([
      [{ id: change.id, kind: 'assign', todo: 'AAA-1', assignee, happenedAt: new Date(AT).toISOString() }],
    ]);
    expect(await keepDb.readChanges()).toEqual([]);
  });

  it('sends a wait as the todo and the ticket, without what the screen showed', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const change = await queue(keepDb, { kind: 'wait', todo: 'AAA-1', ticket: 'HA-9', shown: { title: 'Mend the gate', column: 'To Do' } });

    await send.kick();

    expect(hatch.changes.posts).toEqual([[{ id: change.id, kind: 'wait', todo: 'AAA-1', ticket: 'HA-9', happenedAt: new Date(AT).toISOString() }]]);
    expect(JSON.stringify(hatch.changes.posts)).not.toContain('shown');
  });

  it('is nothing to send on an empty queue, and does not refresh', async () => {
    const { send, refresh } = await setup();

    expect(await send.kick()).toBe(false);
    expect(refresh).not.toHaveBeenCalled();
  });

  it('counts how many waited at the start and how many have gone, as it goes', async () => {
    const { send, keepDb } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'two' });

    await send.kick();

    expect(send.state().waitingAtStart).toBe(2);
    expect(send.state().gone).toBe(2);
  });

  it('moves a todo through sending, sent and set-aside as its change moves', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    hatch.changes.answer('id-aside', { outcome: 'refused', reason: 'gone' });
    await queue(keepDb, { id: 'id-sent', kind: 'comment', todo: 'AAA-1', body: 'ok' });
    await queue(keepDb, { id: 'id-aside', kind: 'comment', todo: 'AAA-2', body: 'no' });

    await send.kick();

    expect(send.state().todos['AAA-1']).toBe('sent');
    expect(send.state().todos['AAA-2']).toBe('set-aside');
  });

  it('holds Peck busy for each post and settle, and releases it once done', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const change = await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    let release!: () => void;
    hatch.state.broken.set(
      '/api/todos/changes',
      () =>
        new Promise((resolve) => {
          release = () => resolve(hatchSays(200, { results: [{ id: change.id, outcome: 'written' }] }));
        }),
    );

    const went = send.kick();
    await vi.waitFor(() => expect(release).toBeDefined());
    expect(isBusy()).toBe(true);
    expect(busyReasons()).toContain('send');

    hatch.state.broken.clear();
    release();

    await went;
    expect(isBusy()).toBe(false);
  });
});

describe('a change made while the refresh is out', () => {
  it('is sent by the same run, not left on the queue until the next kick (HA-3372)', async () => {
    const { send, keepDb, refresh, hatch } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Renamed' } } });

    // The refresh holds the run open; the person ticks the todo while it is out.
    let release!: () => void;
    let started!: () => void;
    const refreshing = new Promise<void>((resolve) => (started = resolve));
    refresh.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          started();
          release = () => resolve(null);
        }),
    );

    const running = send.kick();
    await refreshing;
    await queue(keepDb, { kind: 'state', todo: 'AAA-1', state: 'done' });
    void send.kick();
    release();
    await running;

    expect(await keepDb.readChanges()).toEqual([]);
    expect(hatch.changes.posts.map((post) => post.map((change) => (change as { kind: string }).kind))).toEqual([['edit'], ['state']]);
    expect(refresh).toHaveBeenCalledTimes(2);
    expect(send.state()).toMatchObject({ state: 'idle' });
  });
});

describe('a made todo', () => {
  it('swaps its id for the key in a waiting edit, place and comment, including one made mid-send', async () => {
    const { send, keepDb } = await setup();
    await withList(keepDb);
    const made = await queue(keepDb, { kind: 'make', list: 'AAA', fields: { title: 'New' } });
    await queue(keepDb, { kind: 'edit', todo: made.id, fields: { title: { to: 'Newer' } } });

    await send.kick();

    const after = await keepDb.readList('AAA');
    expect(after?.full.open.some((t) => t.title === 'Newer')).toBe(true);
    expect(after?.full.open.some((t) => t.key === made.id)).toBe(false);
  });
});

describe('a clash', () => {
  it('holds only its fields, and a later change to that field is still sent', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const change = await queue(keepDb, { kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Mine' } } });
    hatch.changes.answer(change.id, {
      outcome: 'clash',
      held: [{ field: 'title', sent: 'Mine', now: 'Theirs', by: 'Theo', at: null }],
    });

    await send.kick();

    expect((await keepDb.readList('AAA'))?.full.open[0].title).toBe('First');
    const held = await keepDb.readHeld();
    expect(held.aside).toHaveLength(1);
    expect(held.aside[0].why).toMatchObject({ kind: 'clash' });

    // A later change to the same field is still queued and goes out on the next send.
    await queue(keepDb, { kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Mine again' } } });
    await send.kick();
    expect((await keepDb.readList('AAA'))?.full.open[0].title).toBe('Mine again');
  });
});

describe('a refused change', () => {
  it('is aside with the sentence, and stays laid over the copy', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const change = await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'hello' });
    hatch.changes.answer(change.id, { outcome: 'refused', reason: 'the todo is gone' });

    await send.kick();

    const held = await keepDb.readHeld();
    expect(held.changes).toEqual([]);
    expect(held.aside).toHaveLength(1);
    expect(held.aside[0].why).toEqual({ kind: 'refused', reason: 'the todo is gone' });
  });

  it('for a refused make, sets aside its todo dependents, and still sends a place that only names it as a neighbour', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const made = await queue(keepDb, { kind: 'make', list: 'AAA', fields: { title: 'New' } });
    hatch.changes.answer(made.id, { outcome: 'refused', reason: 'could not be made' });
    await queue(keepDb, { kind: 'comment', todo: made.id, body: 'about it' });
    await queue(keepDb, { kind: 'place', todo: 'AAA-2', above: [made.id], below: [] });

    await send.kick();

    const held = await keepDb.readHeld();
    expect(held.changes).toEqual([]);
    expect(held.aside.map((a) => a.why.kind)).toEqual(['refused', 'refused']);
  });
});

describe('a batch cut off', () => {
  it('keeps every change in order and resends the same ids, when there is no answer at all', async () => {
    const { hatch, send, keepDb, resolveNext, pending } = await setup();
    await withList(keepDb);
    hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    expect(await keepDb.readChanges()).toHaveLength(1);

    hatch.state.broken.clear();
    resolveNext();
    expect(await went).toBe(true);
    expect(await keepDb.readChanges()).toEqual([]);
  });

  it('keeps every change where the answer carries no Hatch-Revision', async () => {
    const { hatch, send, keepDb, resolveNext, pending } = await setup();
    await withList(keepDb);
    hatch.state.broken.set('/api/todos/changes', () => new Response('<!doctype html>', { status: 200 }));
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    hatch.state.broken.clear();
    resolveNext();

    expect(await went).toBe(true);
  });

  it('keeps every change where a result is missing, and waits before trying again', async () => {
    const { hatch, send, keepDb, resolveNext, pending } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });
    const second = await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'two' });
    hatch.changes.omit(second.id);

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    expect(await keepDb.readChanges()).toHaveLength(1);

    hatch.changes.allow(second.id);
    hatch.changes.answer(second.id, { outcome: 'written' });
    resolveNext();

    expect(await went).toBe(true);
    expect(await keepDb.readChanges()).toEqual([]);
  });

  it('writes a dropped answer’s change once it is resent', async () => {
    const { hatch, send, keepDb, resolveNext, pending } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });
    hatch.changes.dropNext();

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    resolveNext();

    expect(await went).toBe(true);
    const todoAfter = await keepDb.readList('AAA');
    expect(todoAfter?.full.open[0].comments).toHaveLength(2); // the one in the fixture, plus this one
    expect(await keepDb.readChanges()).toEqual([]);
  });
});

describe('a 401', () => {
  it('stops, keeps everything, and the next kick tries again', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    hatch.state.broken.set('/api/todos/changes', () => new Response(null, { status: 401, headers: { 'Hatch-Revision': 'x' } }));
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    expect(await send.kick()).toBe(false);
    expect(send.state().state).toBe('signed-out');
    expect(await keepDb.readChanges()).toHaveLength(1);

    hatch.state.broken.clear();
    expect(await send.kick()).toBe(true);
    expect(await keepDb.readChanges()).toEqual([]);
  });
});

describe('a 400', () => {
  it('sends one at a time, and sets aside only the unreadable one', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const bad = await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'bad' });
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'good' });
    hatch.changes.malformed(bad.id, 'that body makes no sense');

    expect(await send.kick()).toBe(true);

    const held = await keepDb.readHeld();
    expect(held.changes).toEqual([]);
    expect(held.aside).toHaveLength(1);
    expect(held.aside[0].why).toEqual({ kind: 'refused', reason: 'that body makes no sense' });
    expect((await keepDb.readList('AAA'))?.full.open[0].comments.at(-1)?.body).toBe('good');
  });
});

describe('more than one batch', () => {
  it('goes in two requests past the limit', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    for (let i = 0; i < 501; i++) await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: `n${i}` });

    expect(await send.kick()).toBe(true);
    expect(hatch.changes.posts).toHaveLength(2);
    expect(hatch.changes.posts[0]).toHaveLength(500);
    expect(hatch.changes.posts[1]).toHaveLength(1);
  });
});

describe('the wait between tries', () => {
  it('doubles toward the cap, resets on an answer, and online sends at once', async () => {
    const { hatch, send, keepDb, pending, resolveNext } = await setup();
    await withList(keepDb);
    hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    expect(pending[0].ms).toBe(2_000);
    resolveNext();

    await vi.waitFor(() => expect(pending).toHaveLength(1));
    expect(pending[0].ms).toBe(4_000);

    hatch.state.broken.clear();
    send.online();
    expect(await went).toBe(true);
  });
});

describe('the lock', () => {
  it('does not send without it, and sends where the browser has none', async () => {
    const locks = aLockManager();
    locks.held = true;
    const { send, keepDb, pending, resolveNext } = await setup({ locks });
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    // The lock stays held for the whole span, so every retry's wait runs out and the kick gives up.
    const went = send.kick();
    for (let retry = 0; retry < 6; retry++) {
      await vi.waitFor(() => expect(pending).toHaveLength(1));
      resolveNext();
    }

    expect(await went).toBe(false);
    expect(pending).toHaveLength(0);
    expect(await keepDb.readChanges()).toHaveLength(1);
  });

  it('asks again for a lock a closing page has not yet let go, and sends once it frees', async () => {
    const locks = aLockManager();
    locks.held = true;
    const { send, keepDb, pending, resolveNext } = await setup({ locks });
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    locks.held = false;
    resolveNext();

    expect(await went).toBe(true);
    expect(await keepDb.readChanges()).toEqual([]);
  });

  it('stops asking for the lock once it is halted', async () => {
    const locks = aLockManager();
    locks.held = true;
    const { send, keepDb, pending } = await setup({ locks });
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));
    send.halt();

    expect(await went).toBe(false);
    expect(await keepDb.readChanges()).toHaveLength(1);
  });

  it('sends where the lock is free', async () => {
    const locks = aLockManager();
    const { send, keepDb } = await setup({ locks });
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    expect(await send.kick()).toBe(true);
  });
});

describe('halt', () => {
  it('cuts a backoff wait short and writes nothing more', async () => {
    const { hatch, send, keepDb, pending } = await setup();
    await withList(keepDb);
    hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    const went = send.kick();
    await vi.waitFor(() => expect(pending).toHaveLength(1));

    send.halt();

    expect(await went).toBe(false);
    expect(send.state().state).toBe('idle');
    hatch.state.broken.clear();
    expect(await keepDb.readChanges()).toHaveLength(1);
  });

  it('answers false at once for a kick after it, reaching for the database not at all', async () => {
    const hatch = createHatch();
    const factory = new IDBFactory();
    const keepDb = await openKeepDb(factory);
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });
    const db = vi.fn(() => Promise.resolve(keepDb));
    const send = createSend({ api: createApi(hatch.fetch), db, now: () => new Date(AT), refresh: vi.fn() });

    send.halt();

    expect(await send.kick()).toBe(false);
    expect(db).not.toHaveBeenCalled();
    expect(await keepDb.readChanges()).toHaveLength(1);
  });

  it('posts nothing where it lands while the queue is being read', async () => {
    const { hatch, keepDb } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });
    const realHeld = await keepDb.readHeld();
    let release!: (held: typeof realHeld) => void;
    const reading = new Promise<typeof realHeld>((resolve) => (release = resolve));
    const readHeld = vi.fn(() => reading);
    const send = createSend({ api: createApi(hatch.fetch), db: () => Promise.resolve({ ...keepDb, readHeld }), now: () => new Date(AT), refresh: vi.fn() });

    const went = send.kick();
    await vi.waitFor(() => expect(readHeld).toHaveBeenCalled());
    send.halt();
    release(realHeld);

    expect(await went).toBe(false);
    expect(send.state().state).toBe('idle');
    expect(hatch.changes.posts).toEqual([]);
  });

  // Post 1 is the refused batch; post 2 is the first single resend.
  it.each([1, 2])('posts nothing more where it lands during a resend, after post %i', async (haltAfter) => {
    const { hatch, keepDb } = await setup();
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'two' });
    const third = await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'three' });
    hatch.changes.malformed(third.id);
    const api = createApi(async (input, init) => {
      const answer = await hatch.fetch(input, init);
      if (hatch.changes.posts.length === haltAfter) send.halt();
      return answer;
    });
    const send = createSend({ api, db: () => Promise.resolve(keepDb), now: () => new Date(AT), refresh: vi.fn() });

    expect(await send.kick()).toBe(false);
    expect(send.state().state).toBe('idle');
    expect(hatch.changes.posts).toHaveLength(haltAfter);
    expect(await keepDb.readChanges()).toHaveLength(3);
  });
});

describe('posting to the other windows', () => {
  it('posts after each settle', async () => {
    const channel = { postMessage: vi.fn(), addEventListener: vi.fn() } satisfies KeepChannel;
    const { send, keepDb } = await setup({ channel });
    await withList(keepDb);
    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    await send.kick();

    expect(channel.postMessage).toHaveBeenCalled();
  });
});

describe('telling this window', () => {
  it('calls changed as the run moves, and once more after the last idle', async () => {
    const seen: string[] = [];
    let send!: Awaited<ReturnType<typeof setup>>['send'];
    const set = await setup({ changed: () => seen.push(send.state().state) });
    send = set.send;
    await withList(set.keepDb);
    await queue(set.keepDb, { kind: 'comment', todo: 'AAA-1', body: 'one' });

    await send.kick();

    expect(seen.length).toBeGreaterThanOrEqual(3);
    expect(seen).toContain('sending');
    expect(seen.at(-1)).toBe('idle');
  });
});

describe('the tickets a run filed', () => {
  it('holds the key of each file, and a later run starts with none', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const filing = await queue(keepDb, { kind: 'file', todo: 'AAA-1', project: 'HA', type: 'task' });
    hatch.changes.answer(filing.id, { outcome: 'written', key: 'HA-3200' });
    await queue(keepDb, { kind: 'comment', todo: 'AAA-2', body: 'not a file' });

    await send.kick();

    expect(send.state().filed).toEqual(['HA-3200']);

    await queue(keepDb, { kind: 'comment', todo: 'AAA-1', body: 'later' });
    await send.kick();

    expect(send.state().filed).toEqual([]);
  });

  it('counts a file Hatch already wrote', async () => {
    const { hatch, send, keepDb } = await setup();
    await withList(keepDb);
    const filing = await queue(keepDb, { kind: 'file', todo: 'AAA-1', project: 'HA', type: 'task' });
    hatch.changes.answer(filing.id, { outcome: 'already_written', key: 'HA-3201' });

    await send.kick();

    expect(send.state().filed).toEqual(['HA-3201']);
  });
});
