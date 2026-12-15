import { IDBFactory } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { PECK_DB_NAME } from '@hatch/ui/peckPhone';
import { openKeepDb, STEPS, VERSION, type Step } from './db';
import { createKeep, REFRESH_EVERY_MS, type Keep, type KeepChannel, type KeepPage } from './keep';
import { LOOK_KEY, readLook } from '../lib/focusLook';
import { isWaiting } from '../lib/ticketLinks';
import type { Locks } from './send';
import { readMarker, writeMarker } from './signOut';
import { aSignInPage, createHatch, fakeSession, full, hatchSays, summary, todo } from './testKit';
import type { Failure } from './types';

const AT = Date.UTC(2026, 11, 5, 9, 14);

function aPage() {
  const window = new EventTarget();
  const document = Object.assign(new EventTarget(), { visibilityState: 'visible' as DocumentVisibilityState });
  const page = {
    addEventListener: window.addEventListener.bind(window),
    removeEventListener: window.removeEventListener.bind(window),
    document,
  } as unknown as KeepPage;
  return { page, window, document };
}

function setup(
  options: {
    persist?: () => Promise<boolean> | boolean;
    withStorage?: boolean;
    onLine?: () => boolean;
    wait?: (ms: number, signal: AbortSignal) => Promise<void>;
    newId?: () => string;
    locks?: Locks;
  } = {},
) {
  const hatch = createHatch();
  const factory = new IDBFactory();
  const clock = { at: AT };
  const persist = vi.fn(async () => (options.persist ? await options.persist() : true));
  const session = fakeSession();
  const keep = createKeep({
    fetch: hatch.fetch,
    indexedDB: factory,
    session,
    storage: options.withStorage === false ? undefined : { persist },
    onLine: options.onLine,
    wait: options.wait,
    now: () => new Date(clock.at),
    newId: options.newId,
    locks: options.locks,
  });
  /** A second look at the same database, as another tab or a later session has. */
  const inspect = async () => {
    const db = await openKeepDb(factory);
    return {
      lists: await db.readLists(),
      owner: await db.readMeta('owner'),
      persisted: await db.readMeta('persist'),
      close: () => db.close(),
    };
  };
  return { hatch, factory, clock, persist, keep, inspect, session };
}

describe('the first fill', () => {
  it('keeps every list the person is in, whole, with their role and the owner of the database', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1', ['One', 'Two'], 'owner');
    hatch.hold('BBB', 'b1', ['Three'], 'member');

    expect(await keep.refresh()).toBeNull();

    const kept = await inspect();
    expect(kept.lists.map((row) => row.key)).toEqual(['AAA', 'BBB']);
    expect(kept.lists[0]).toEqual({
      key: 'AAA',
      myRole: 'owner',
      mark: 'a1',
      answeredAt: AT,
      list: summary('AAA', 'owner'),
      full: full('AAA', 'a1', ['One', 'Two']),
    });
    expect(kept.lists[1].myRole).toBe('member');
    // The todo keeps all its fields: linked ticket, comments, events, who asked.
    expect(kept.lists[0].full.open[0]).toEqual(todo('AAA-1', 'One'));
    expect(kept.lists[0].full.askedByNames).toEqual(['Theo']);
    expect(kept.owner).toEqual({ kind: 'person', name: 'Mary' });
    kept.close();
  });

  it('asks the browser to keep its storage once, and remembers the answer', async () => {
    const { hatch, keep, persist, inspect, clock } = setup({ persist: () => false });
    hatch.hold('AAA', 'a1');

    await keep.refresh();
    clock.at += 1000;
    await keep.refresh();

    expect(persist).toHaveBeenCalledTimes(1);
    const kept = await inspect();
    expect(kept.persisted).toEqual({ granted: false, at: AT });
    kept.close();
  });

  it('works where the browser has no storage to ask', async () => {
    const { hatch, keep } = setup({ withStorage: false });
    hatch.hold('AAA', 'a1');

    expect(await keep.refresh()).toBeNull();
    expect(await keep.readLists()).toHaveLength(1);
  });

  it('reads a list by its key, and finds nothing for one it does not hold', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    expect((await keep.readList('AAA'))?.mark).toBe('a1');
    expect(await keep.readList('ZZZ')).toBeUndefined();
  });

  it('answers the owner once the first refresh has written one, and nothing before', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');

    expect(await keep.owner()).toBeUndefined();

    await keep.refresh();

    expect(await keep.owner()).toEqual({ kind: 'person', name: 'Mary' });
  });
});

describe('the time counted on a todo', () => {
  const withTime = (mark: string, seconds: number) => {
    const list = full('AAA', mark);
    list.open[0] = {
      ...list.open[0],
      countedSeconds: seconds,
      countedByPerson: [
        { personId: 'p2', name: 'Theo', countedSeconds: seconds - 60 },
        { personId: 'p1', name: 'Mary', countedSeconds: 60 },
      ],
    };
    return list;
  };

  it('is kept in all and for each person, and a changed total reaches the copy with a new mark', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.fulls.set('AAA', withTime('a1', 600));
    await keep.refresh();

    const [first] = await keep.readLists();
    expect(first.full.open[0].countedSeconds).toBe(600);
    expect(first.full.open[0].countedByPerson).toEqual([
      { personId: 'p2', name: 'Theo', countedSeconds: 540 },
      { personId: 'p1', name: 'Mary', countedSeconds: 60 },
    ]);

    hatch.state.fulls.set('AAA', withTime('a2', 900));
    await keep.refresh();

    const [second] = await keep.readLists();
    expect(second.mark).toBe('a2');
    expect(second.full.open[0].countedSeconds).toBe(900);
    expect(second.full.open[0].countedByPerson?.[0].countedSeconds).toBe(840);
  });
});

describe('a later refresh', () => {
  it('sends each list’s mark, and an unchanged list moves only when Hatch last answered', async () => {
    const { hatch, keep, inspect, clock } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    const before = await inspect();
    before.close();

    clock.at += 5 * 60_000;
    hatch.calls.length = 0;
    await keep.refresh();

    expect(hatch.callsTo('/api/lists/AAA/full')).toEqual([{ path: '/api/lists/AAA/full', mark: 'a1' }]);
    const after = await inspect();
    expect(after.lists[0].answeredAt).toBe(AT + 5 * 60_000);
    expect({ ...after.lists[0], answeredAt: 0 }).toEqual({ ...before.lists[0], answeredAt: 0 });
    after.close();
  });

  it('reads who is there once on each refresh, and never replaces the owner', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    hatch.state.me = { kind: 'person', name: 'Somebody else' };
    await keep.refresh();

    // One read for each refresh, never two in one: it carries the clock too.
    expect(hatch.callsTo('/api/me')).toHaveLength(2);
    const kept = await inspect();
    expect(kept.owner).toEqual({ kind: 'person', name: 'Mary' });
    kept.close();
  });

  it('takes a changed list whole', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1', ['One']);
    hatch.hold('BBB', 'b1');
    await keep.refresh();

    hatch.hold('AAA', 'a2', ['One', 'Two']);
    await keep.refresh();

    const [a, b] = await keep.readLists();
    expect(a.mark).toBe('a2');
    expect(a.full.open.map((t) => t.title)).toEqual(['One', 'Two']);
    expect(b.mark).toBe('b1');
  });

  it('takes the role from the list of lists even where the list itself did not move', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1', ['One'], 'owner');
    await keep.refresh();

    hatch.state.lists = [summary('AAA', 'member')];
    await keep.refresh();

    expect((await keep.readList('AAA'))?.myRole).toBe('member');
  });

  it('brings in a list the person was added to', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    hatch.hold('BBB', 'b1');
    await keep.refresh();

    expect((await keep.readLists()).map((row) => row.key)).toEqual(['AAA', 'BBB']);
  });

  it('drops a list the person left, or that is gone, and only on Hatch’s own answer', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.hold('BBB', 'b1');
    hatch.hold('CCC', 'c1');
    await keep.refresh();

    hatch.drop('BBB');
    hatch.drop('CCC');
    await keep.refresh();

    expect((await keep.readLists()).map((row) => row.key)).toEqual(['AAA']);
  });

  it('leaves a list alone for a round when its own read says there is none, until the list of lists settles it', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.hold('BBB', 'b1');
    await keep.refresh();

    // Hatch still names BBB, but its read answers 404 this once.
    hatch.state.fulls.delete('BBB');
    expect(await keep.refresh()).toBeNull();

    expect((await keep.readLists()).map((row) => row.key)).toEqual(['AAA', 'BBB']);
  });

  it('shares a refresh already running', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');

    await Promise.all([keep.refresh(), keep.refresh(), keep.refresh()]);

    expect(hatch.callsTo('/api/lists')).toHaveLength(1);
  });
});

describe('a refresh that does not work', () => {
  const unhappy: [string, () => Response | Promise<Response>, Failure][] = [
    ['a fetch that throws', () => Promise.reject(new TypeError('Failed to fetch')), 'no-signal'],
    ['an answer with no Hatch-Revision', aSignInPage, 'no-signal'],
    ['a 401', () => hatchSays(401), 'signed-out'],
    ['a person waiting for approval', () => hatchSays(403, { error: 'pending_approval' }), 'signed-out'],
    ['another refusal', () => hatchSays(403, { error: 'peck_off' }), 'hatch-failing'],
    ['a 500', () => hatchSays(500), 'hatch-failing'],
    ['a body that is not JSON', () => new Response('<oops>', { status: 200, headers: { 'Hatch-Revision': 'x' } }), 'hatch-failing'],
    ['a body of the wrong shape', () => hatchSays(200, { lists: [] }), 'hatch-failing'],
  ];

  const route = (where: 'the list of lists' | 'a list') => (where === 'a list' ? '/api/lists/BBB/full' : '/api/lists');

  describe.each(['the list of lists', 'a list'] as const)('on %s', (where) => {
    it.each(unhappy)('says why on %s, and changes nothing', async (_, answer, reason) => {
      const { hatch, keep, inspect, clock } = setup();
      hatch.hold('AAA', 'a1', ['One']);
      hatch.hold('BBB', 'b1', ['Two']);
      await keep.refresh();
      const before = await inspect();
      before.close();

      // Everything moves on in Hatch, so a copy that took any of it would show.
      hatch.hold('AAA', 'a2', ['One', 'More']);
      hatch.hold('BBB', 'b2', ['Two', 'More']);
      hatch.drop('CCC');
      hatch.state.broken.set(route(where), answer);
      clock.at += 60_000;

      expect(await keep.refresh()).toBe(reason);

      expect(keep.status()).toEqual({ lastTried: AT + 60_000, failure: reason });
      const after = await inspect();
      expect(after.lists).toEqual(before.lists);
      after.close();
    });
  });

  it('leaves every list as it was when the second of two reads is cut off', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1', ['One']);
    hatch.hold('BBB', 'b1', ['Two']);
    await keep.refresh();
    const before = await inspect();
    before.close();

    hatch.hold('AAA', 'a2', ['One', 'More']);
    hatch.hold('BBB', 'b2', ['Two', 'More']);
    hatch.state.broken.set('/api/lists/BBB/full', () => Promise.reject(new TypeError('network error')));

    expect(await keep.refresh()).toBe('no-signal');

    const after = await inspect();
    expect(after.lists).toEqual(before.lists);
    after.close();
  });

  it('writes nothing from a first fill that fails, not even the owner', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.hold('BBB', 'b1');
    hatch.state.broken.set('/api/lists/BBB/full', () => hatchSays(500));

    expect(await keep.refresh()).toBe('hatch-failing');

    const kept = await inspect();
    expect(kept.lists).toEqual([]);
    expect(kept.owner).toBeUndefined();
    kept.close();
  });

  it('says signed out when Hatch cannot name who is asking, and writes nothing', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.broken.set('/api/me', () => hatchSays(204));

    expect(await keep.refresh()).toBe('signed-out');

    const kept = await inspect();
    expect(kept.lists).toEqual([]);
    kept.close();
  });

  it('does not send the page to sign in', async () => {
    const replace = vi.fn();
    vi.stubGlobal('location', { pathname: '/peck/', search: '', replace });
    try {
      const { hatch, keep } = setup();
      hatch.state.broken.set('/api/lists', () => hatchSays(401));

      expect(await keep.refresh()).toBe('signed-out');
      expect(replace).not.toHaveBeenCalled();
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('is a storage failure where the database will not open, and a later refresh can still work', async () => {
    const hatch = createHatch();
    hatch.hold('AAA', 'a1');
    let broken = true;
    const real = new IDBFactory();
    const indexedDB = {
      open: (...args: Parameters<IDBFactory['open']>) => {
        if (broken) throw new DOMException('no storage here', 'SecurityError');
        return real.open(...args);
      },
    } as unknown as IDBFactory;
    const keep = createKeep({ fetch: hatch.fetch, indexedDB, session: fakeSession(), now: () => new Date(AT) });

    expect(await keep.refresh()).toBe('storage');
    expect(hatch.calls).toEqual([]);

    broken = false;
    expect(await keep.refresh()).toBeNull();
    expect(keep.status().failure).toBeNull();
  });

  it('clears the reason when the next refresh works', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.broken.set('/api/lists', () => hatchSays(500));
    await keep.refresh();
    expect(keep.status().failure).toBe('hatch-failing');

    hatch.state.broken.clear();
    await keep.refresh();

    expect(keep.status()).toEqual({ lastTried: AT, failure: null });
  });
});

describe('reading after Peck is closed', () => {
  it('finds every list in a new session with no signal at all', async () => {
    const { hatch, factory, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.hold('BBB', 'b1');
    await keep.refresh();

    const offline = vi.fn(() => Promise.reject(new TypeError('offline')));
    const later = createKeep({ fetch: offline, indexedDB: factory, session: fakeSession(), now: () => new Date(AT + 1000) });

    expect((await later.readLists()).map((row) => row.key)).toEqual(['AAA', 'BBB']);
    expect(await later.refresh()).toBe('no-signal');
    expect((await later.readLists()).map((row) => row.key)).toEqual(['AAA', 'BBB']);
  });
});

describe('the database’s version', () => {
  it('is a number, and has one step for each version', () => {
    expect(VERSION).toBe(3);
    expect(STEPS).toHaveLength(VERSION);
  });

  it('adds the queue to a phone at version 1, and keeps its lists and its owner', async () => {
    const factory = new IDBFactory();
    // The database as the build before the queue made it, written without this build's help.
    const row = { key: 'AAA', myRole: 'owner', mark: 'a1', answeredAt: AT, list: summary('AAA'), full: full('AAA', 'a1') };
    await new Promise<void>((resolve, reject) => {
      const request = factory.open(PECK_DB_NAME, 1);
      request.onupgradeneeded = () => STEPS[0](request.result, request.transaction!);
      request.onerror = () => reject(request.error);
      request.onsuccess = () => {
        const transaction = request.result.transaction(['lists', 'meta'], 'readwrite');
        transaction.objectStore('lists').put(row);
        transaction.objectStore('meta').put({ kind: 'person', name: 'Mary' }, 'owner');
        transaction.oncomplete = () => {
          request.result.close();
          resolve();
        };
      };
    });

    const now = await openKeepDb(factory);

    expect(await now.readLists()).toEqual([row]);
    expect(await now.readMeta('owner')).toEqual({ kind: 'person', name: 'Mary' });
    expect(await now.readChanges()).toEqual([]);
    now.close();
  });

  it('reaches a later shape by a step that keeps what is there', async () => {
    const factory = new IDBFactory();
    const first = await openKeepDb(factory);
    await first.commit({
      put: [{ key: 'AAA', myRole: 'owner', mark: 'a1', answeredAt: AT, list: summary('AAA'), full: full('AAA', 'a1') }],
      touch: [],
      remove: [],
      owner: { kind: 'person', name: 'Mary' },
    });
    first.close();

    const seen: number[] = [];
    const next: Step = (db, transaction) => {
      seen.push(VERSION + 1);
      transaction.objectStore('lists').createIndex('byMark', 'mark');
      db.createObjectStore('drafts', { keyPath: 'id' });
    };

    const second = await openKeepDb(factory, [...STEPS, next]);

    expect(seen).toEqual([VERSION + 1]);
    expect((await second.readLists()).map((row) => row.key)).toEqual(['AAA']);
    expect(await second.readMeta('owner')).toEqual({ kind: 'person', name: 'Mary' });
    second.close();
  });

  it('runs each missing step in order, from the version the phone is at', async () => {
    const factory = new IDBFactory();
    (await openKeepDb(factory)).close();

    const seen: string[] = [];
    const steps: Step[] = [...STEPS, () => void seen.push('3'), () => void seen.push('4')];
    (await openKeepDb(factory, steps)).close();

    expect(seen).toEqual(['3', '4']);
  });

  it('lets another tab upgrade by closing its own connection, and opens again after', async () => {
    const { hatch, factory, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    (await openKeepDb(factory, [...STEPS, () => {}])).close();

    // The keep's connection was closed for the upgrade; the next read opens a new one.
    // It is built for an older version than the database is now at, so it cannot open: a storage failure, not a hang.
    hatch.hold('BBB', 'b1');
    expect(await keep.refresh()).toBe('storage');
  });
});

describe('what tells a screen', () => {
  it('moves the version and calls every subscriber after a refresh, and not once unsubscribed', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    const heard = vi.fn();
    const stop = keep.subscribe(heard);
    const before = keep.version();

    await keep.refresh();
    expect(heard).toHaveBeenCalledTimes(1);
    expect(keep.version()).toBeGreaterThan(before);

    stop();
    await keep.refresh();
    expect(heard).toHaveBeenCalledTimes(1);
  });

  it('tells them of a failure too', async () => {
    const { hatch, keep } = setup();
    hatch.state.broken.set('/api/lists', () => hatchSays(500));
    const heard = vi.fn();
    keep.subscribe(heard);

    await keep.refresh();

    expect(heard).toHaveBeenCalledTimes(1);
  });
});

describe('when it looks again', () => {
  beforeEach(() => {
    // The fake database needs real timers for itself; only the interval is faked.
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  const looks = (hatch: ReturnType<typeof createHatch>) => hatch.callsTo('/api/lists').length;
  const settled = async (hatch: ReturnType<typeof createHatch>, count: number) =>
    vi.waitFor(() => expect(looks(hatch)).toBe(count));

  it('looks at once, when it opens', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    const { page } = aPage();

    const stop = keep.start(page);
    await settled(hatch, 1);
    stop();
  });

  it('looks when it comes back to the front, and not when it goes away', async () => {
    const { hatch, keep } = setup();
    const { page, document } = aPage();
    const stop = keep.start(page);
    await settled(hatch, 1);

    document.visibilityState = 'hidden';
    document.dispatchEvent(new Event('visibilitychange'));
    document.visibilityState = 'visible';
    document.dispatchEvent(new Event('visibilitychange'));

    await settled(hatch, 2);
    stop();
  });

  it('looks when signal returns, however the browser says it is online', async () => {
    const { hatch, keep } = setup();
    const { page, window } = aPage();
    const stop = keep.start(page);
    await settled(hatch, 1);

    window.dispatchEvent(new Event('online'));

    await settled(hatch, 2);
    stop();
  });

  it('looks every minute while in front, and not while hidden', async () => {
    const { hatch, keep } = setup();
    const { page, document } = aPage();
    const stop = keep.start(page);
    await settled(hatch, 1);

    vi.advanceTimersByTime(REFRESH_EVERY_MS);
    await settled(hatch, 2);

    document.visibilityState = 'hidden';
    vi.advanceTimersByTime(REFRESH_EVERY_MS * 3);
    // Let anything that was going to start start before counting.
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(looks(hatch)).toBe(2);

    document.visibilityState = 'visible';
    vi.advanceTimersByTime(REFRESH_EVERY_MS);
    await settled(hatch, 3);
    stop();
  });

  it('stops looking when stopped', async () => {
    const { hatch, keep } = setup();
    const { page, window, document } = aPage();
    const stop = keep.start(page);
    await settled(hatch, 1);

    stop();
    window.dispatchEvent(new Event('online'));
    document.dispatchEvent(new Event('visibilitychange'));
    vi.advanceTimersByTime(REFRESH_EVERY_MS * 2);
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(looks(hatch)).toBe(1);
  });
});

describe('leaving', () => {
  it('counts the queue and the aside rows, and reads signal', async () => {
    const { hatch, keep } = setup({ onLine: () => true });
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });

    expect(await keep.leaving()).toEqual({ waiting: 1, aside: 0, signal: true });
  });

  it('counts a change set aside too, since it is unsent the same way', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    const change = await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    hatch.changes.answer(change.id, { outcome: 'refused', reason: 'gone' });
    await keep.sendFirst();

    expect(await keep.leaving()).toEqual({ waiting: 0, aside: 1, signal: true });
  });

  it('has no signal where the browser is offline', async () => {
    const { keep } = setup({ onLine: () => false });

    expect((await keep.leaving()).signal).toBe(false);
  });

  it('has no signal where the last refresh found none, even online', async () => {
    const { hatch, keep } = setup({ onLine: () => true });
    hatch.state.broken.set('/api/lists', aSignInPage);
    await keep.refresh();

    expect((await keep.leaving()).signal).toBe(false);
  });

  it('has no signal where the sender is waiting to retry, though the last refresh answered', async () => {
    const hangs = () => new Promise<void>(() => {});
    const { hatch, keep } = setup({ wait: hangs });
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    await keep.sendFirst();

    expect(await keep.leaving()).toEqual({ waiting: 1, aside: 0, signal: false });
  });
});

describe('sendFirst', () => {
  it('answers nothing waiting on an empty queue', async () => {
    const { keep } = setup();

    expect(await keep.sendFirst()).toEqual({ waiting: 0, aside: 0 });
  });

  it('shows a change set aside once the send settles', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    const change = await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    hatch.changes.answer(change.id, { outcome: 'refused', reason: 'gone' });

    expect(await keep.sendFirst()).toEqual({ waiting: 0, aside: 1 });
  });

  it('does not wait out a sender stuck retrying', async () => {
    const hangs = () => new Promise<void>(() => {});
    const { hatch, keep } = setup({ wait: hangs });
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });

    expect(await keep.sendFirst()).toEqual({ waiting: 1, aside: 0 });
    expect(keep.sendState().state).toBe('waiting');
  });
});

describe('signing out', () => {
  it('clears the database, marks it owed, tells Hatch, and marks it done', async () => {
    const { hatch, keep, factory, session } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    expect(await keep.signOut()).toBe('signed-out');

    expect(readMarker(session)).toBe('done');
    expect(await factory.databases()).toEqual([]);
    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
  });

  it('leaves the look Focus is worn in alone: it says nothing about a todo', async () => {
    const kept = new Map([[LOOK_KEY, 'orange']]);
    vi.stubGlobal('localStorage', {
      getItem: (key: string) => kept.get(key) ?? null,
      setItem: (key: string, value: string) => void kept.set(key, value),
      removeItem: (key: string) => void kept.delete(key),
      clear: () => kept.clear(),
    });
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    expect(await keep.signOut()).toBe('signed-out');

    expect(readLook()).toBe('orange');
    expect(kept.get(LOOK_KEY)).toBe('orange');
    vi.unstubAllGlobals();
  });

  it('leaves the marker owed where the call cannot be read', async () => {
    const { hatch, keep, session } = setup();
    hatch.state.broken.set('/api/auth/sign-out', aSignInPage);

    expect(await keep.signOut()).toBe('owed');
    expect(readMarker(session)).toBe('owed');
  });

  it('leaves the marker owed where the call drops', async () => {
    const { hatch, keep, session } = setup();
    hatch.state.broken.set('/api/auth/sign-out', () => Promise.reject(new TypeError('offline')));

    expect(await keep.signOut()).toBe('owed');
    expect(readMarker(session)).toBe('owed');
  });

  it('posts the sign-out once where something else settles the marker as soon as it is owed', async () => {
    const { hatch, keep, session } = setup();
    // What App does: the marker changing sends it off to tell Hatch.
    keep.subscribe(() => void keep.settleOwed());

    expect(await keep.signOut()).toBe('signed-out');

    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
    expect(readMarker(session)).toBe('done');
  });

  it('keeps the marker owed, with one call, where the shared call drops', async () => {
    const { hatch, keep, session } = setup();
    keep.subscribe(() => void keep.settleOwed());
    hatch.state.broken.set('/api/auth/sign-out', () => Promise.reject(new TypeError('offline')));

    expect(await keep.signOut()).toBe('owed');

    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
    expect(readMarker(session)).toBe('owed');
  });

  it('clears whether or not a queue was waiting', async () => {
    const { hatch, keep, factory } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });

    expect(await keep.signOut()).toBe('signed-out');
    expect(await factory.databases()).toEqual([]);
  });

  it('leaves no database behind a look that was waiting on a send to retry', async () => {
    const { hatch, keep, factory } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    const { page } = aPage();
    const stop = keep.start(page);
    await vi.waitFor(() => expect(keep.sendState().state).toBe('waiting'));
    const before = hatch.callsTo('/api/lists').length;

    await keep.signOut();
    // The look's own refresh runs on behind `signOut`; give it the time to do its worst.
    await new Promise((resolve) => setTimeout(resolve, 50));

    expect(hatch.callsTo('/api/lists')).toHaveLength(before);
    expect(await factory.databases()).toEqual([]);
    stop();
  });

  it('refuses to read or write once a marker is set', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    await keep.signOut();

    expect(await keep.refresh()).toBe('storage');
    await expect(keep.readChanges()).rejects.toThrow();
    await expect(keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' })).rejects.toThrow();
  });

  it('clears the marker, so the gate opens again', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    await keep.signOut();

    keep.clearMarker();

    expect(keep.marker()).toBe('none');
    hatch.hold('BBB', 'b1');
    expect(await keep.refresh()).toBeNull();
  });
});

describe('two windows on one phone', () => {
  it('a window that hears signed-out treats the marker as set', async () => {
    const hatch = createHatch();
    const factory = new IDBFactory();
    const session = fakeSession();
    const ends: { listeners: (() => void)[] }[] = [];
    const channelFor = (): KeepChannel => {
      const own = { listeners: [] as (() => void)[] };
      ends.push(own);
      return {
        addEventListener: (_, listener) => void own.listeners.push(listener),
        postMessage: () => ends.filter((end) => end !== own).forEach((end) => end.listeners.forEach((listener) => listener())),
      };
    };
    const a = createKeep({ fetch: hatch.fetch, indexedDB: factory, session, now: () => new Date(AT), channel: channelFor });
    const b = createKeep({ fetch: hatch.fetch, indexedDB: factory, session, now: () => new Date(AT), channel: channelFor });
    const heard = vi.fn();
    b.subscribe(heard);
    a.subscribe(() => {});
    hatch.hold('AAA', 'a1');
    await a.refresh();

    await a.signOut();

    expect(heard).toHaveBeenCalled();
    expect(b.marker()).toBe('done');
  });
});

describe('settleOwed, and what start does with a marker', () => {
  it('makes the owed call and nothing else, on the first look', async () => {
    const { hatch, keep, session } = setup();
    writeMarker(session, 'owed');
    const { page } = aPage();

    const stop = keep.start(page);
    await vi.waitFor(() => expect(readMarker(session)).toBe('done'));

    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
    expect(hatch.callsTo('/api/lists')).toEqual([]);
    stop();
  });

  it('does nothing at all once Hatch has already been told', async () => {
    const { hatch, keep, session } = setup();
    writeMarker(session, 'done');
    const { page } = aPage();

    const stop = keep.start(page);
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(hatch.calls).toEqual([]);
    stop();
  });

  it('shares one call to Hatch between look, online and the front', async () => {
    const { hatch, keep, session } = setup();
    writeMarker(session, 'owed');

    await Promise.all([keep.settleOwed(), keep.settleOwed(), keep.settleOwed()]);

    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
  });

  it('does nothing where there is no marker to settle', async () => {
    const { hatch, keep } = setup();

    await keep.settleOwed();

    expect(hatch.calls).toEqual([]);
  });
});

describe('telling this window of the sender', () => {
  it('calls a subscriber as the sender moves, and last when it is idle again', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1', ['One']);
    await keep.refresh();
    const states: string[] = [];
    keep.subscribe(() => states.push(keep.sendState().state));

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'hello' });
    await vi.waitFor(() => expect(keep.sendState()).toMatchObject({ state: 'idle', gone: 1 }));

    expect(states).toContain('sending');
    expect(states.at(-1)).toBe('idle');
  });
});

describe('what Hatch held back', () => {
  it('lists a refused change from readAside, and nothing before one is refused', async () => {
    let made = 0;
    const { hatch, keep } = setup({ newId: () => `00000000-0000-4000-8000-00000000000${++made}` });
    hatch.hold('AAA', 'a1', ['One']);
    await keep.refresh();
    expect(await keep.readAside()).toEqual([]);
    hatch.changes.answer('00000000-0000-4000-8000-000000000001', { outcome: 'refused', reason: 'Not yours to change' });

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'hello' });
    await vi.waitFor(async () => expect(await keep.readAside()).toHaveLength(1));

    const [aside] = await keep.readAside();
    expect(aside.why).toEqual({ kind: 'refused', reason: 'Not yours to change' });
    expect(aside.change).toMatchObject({ kind: 'comment', todo: 'AAA-1' });
  });
});

describe('the last list used', () => {
  it('is none until one is set', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();

    expect(await keep.lastList()).toBeUndefined();
  });

  it('is kept across a reopen of the phone’s database', async () => {
    const { hatch, keep, factory, clock } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    await keep.setLastList('AAA');

    const later = createKeep({ fetch: hatch.fetch, indexedDB: factory, session: fakeSession(), now: () => new Date(clock.at) });

    expect(await later.lastList()).toBe('AAA');
  });

  it('is gone after signing out', async () => {
    const { hatch, keep, factory } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    await keep.setLastList('AAA');

    await keep.signOut();

    expect(await factory.databases()).toEqual([]);
    const fresh = createKeep({ fetch: hatch.fetch, indexedDB: factory, session: fakeSession(), now: () => new Date(AT) });
    expect(await fresh.lastList()).toBeUndefined();
  });
});

describe('the names a list has heard from', () => {
  const names = [
    { name: 'Theo', personId: null, lastHeardAt: '2026-12-04T09:00:00+00:00', count: 3 },
    { name: 'Mary', personId: 'p1', lastHeardAt: null, count: 0 },
  ];

  it('is asked for after a changed list, and kept with it', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.heards.set('AAA', names);

    await keep.refresh();

    expect(hatch.callsTo('/api/lists/AAA/heard')).toEqual([{ path: '/api/lists/AAA/heard', mark: null }]);
    const kept = await inspect();
    expect(kept.lists[0].heard).toEqual(names);
    kept.close();
  });

  it('is not asked for again while the list has not changed and the copy holds them', async () => {
    const { hatch, keep, inspect, clock } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.heards.set('AAA', names);
    await keep.refresh();

    clock.at += 60_000;
    hatch.calls.length = 0;
    await keep.refresh();

    expect(hatch.callsTo('/api/lists/AAA/heard')).toEqual([]);
    const kept = await inspect();
    expect(kept.lists[0].heard).toEqual(names);
    expect(kept.lists[0].answeredAt).toBe(AT + 60_000);
    kept.close();
  });

  it('is fetched once for a list whose copy has none, though Hatch says the list has not changed', async () => {
    const { hatch, keep, inspect, clock } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    hatch.state.heards.set('AAA', names);

    clock.at += 60_000;
    hatch.calls.length = 0;
    await keep.refresh();
    await keep.refresh();

    expect(hatch.callsTo('/api/lists/AAA/heard')).toHaveLength(1);
    const kept = await inspect();
    expect(kept.lists[0].heard).toEqual(names);
    expect(kept.lists[0].answeredAt).toBe(AT + 60_000);
    expect(kept.lists[0].mark).toBe('a1');
    kept.close();
  });

  it('keeps the names the copy had where Hatch has none to give', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.heards.set('AAA', names);
    await keep.refresh();

    hatch.hold('AAA', 'a2', ['First', 'More']);
    hatch.state.heards.delete('AAA');

    expect(await keep.refresh()).toBeNull();

    const kept = await inspect();
    expect(kept.lists[0].mark).toBe('a2');
    expect(kept.lists[0].heard).toEqual(names);
    kept.close();
  });

  it('leaves the last copy whole when the call fails, and says why', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.heards.set('AAA', names);
    await keep.refresh();
    const before = await inspect();
    before.close();

    hatch.hold('AAA', 'a2', ['First', 'More']);
    hatch.state.broken.set('/api/lists/AAA/heard', () => Promise.reject(new TypeError('Failed to fetch')));

    expect(await keep.refresh()).toBe('no-signal');

    const after = await inspect();
    expect(after.lists).toEqual(before.lists);
    after.close();
  });

  it('is a failing Hatch where the answer is not a list of names', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.broken.set('/api/lists/AAA/heard', () => hatchSays(200, [{ nope: 1 }]));

    expect(await keep.refresh()).toBe('hatch-failing');
    expect(await keep.readLists()).toEqual([]);
  });
});

describe('the stretch kept on the phone', () => {
  /** A sender that never gets the lock, so what is queued stays queued. */
  const NO_LOCKS: Locks = {
    request: (async (_name: string, _options: unknown, callback: (lock: null) => unknown) => callback(null)) as Locks['request'],
  };
  const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
  const seconds = (n: number) => n * 1000;

  async function aPhone(held = true) {
    let made = 0;
    const phone = setup({ newId: () => id(++made), locks: held ? NO_LOCKS : undefined });
    phone.hatch.hold('AAA', 'a1', ['One', 'Two']);
    await phone.keep.refresh();
    return phone;
  }

  /** Another window of the same browser: its own `keep` over the same database. */
  const another = (phone: Awaited<ReturnType<typeof aPhone>>, withLocks = true) =>
    createKeep({
      fetch: phone.hatch.fetch,
      indexedDB: phone.factory,
      session: phone.session,
      now: () => new Date(phone.clock.at),
      locks: withLocks ? NO_LOCKS : undefined,
    });

  const queued = (keep: Keep) => keep.readChanges();

  const shownTodo = async (keep: Keep, key: string) => {
    const every = (await keep.shownLists()).flatMap((row) => [...row.full.open, ...row.full.closed]);
    return every.find((todo) => todo.key === key)!;
  };

  it('ends the open stretch into the queue when another todo is opened, and opens the new one at now', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');

    clock.at += seconds(65);
    await keep.openStretch('AAA', 'AAA-2');

    expect(await queued(keep)).toEqual([
      {
        seq: 1,
        id: id(1),
        list: 'AAA',
        kind: 'time',
        todo: 'AAA-1',
        startedAt: new Date(AT).toISOString(),
        ranSeconds: 65,
        madeAt: AT + seconds(65),
      },
    ]);
    expect(await keep.stretch()).toEqual({ list: 'AAA', todo: 'AAA-2', startedAt: AT + seconds(65), banked: 0 });
  });

  it('changes nothing when the open todo is opened again, as a reload does', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(30);

    await keep.openStretch('AAA', 'AAA-1');

    expect(await queued(keep)).toEqual([]);
    expect((await keep.stretch())?.startedAt).toBe(AT);
  });

  it('drops a stretch of nine seconds and keeps one of exactly ten', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(9) + 999;
    await keep.endStretch();

    expect(await queued(keep)).toEqual([]);
    expect(await keep.stretch()).toBeUndefined();

    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(10);
    await keep.endStretch();

    expect((await queued(keep)).map((change) => change.kind === 'time' && change.ranSeconds)).toEqual([10]);
  });

  it('counts whole seconds, and sends no counted seconds of its own', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(42) + 900;
    await keep.endStretch();

    const [change] = await queued(keep);
    expect(change).toMatchObject({ kind: 'time', ranSeconds: 42 });
    expect(change).not.toHaveProperty('countedSeconds');
  });

  it('answers the seconds queued on a pause, and nothing where none is open', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(20);

    expect(await keep.pauseStretch()).toBe(20);
    expect(await keep.stretch()).toBeUndefined();
    expect(await queued(keep)).toHaveLength(1);
    expect(await keep.pauseStretch()).toBe(0);
  });

  it('ends at the moment named for a todo closed elsewhere, but never after now', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(120);
    await keep.endStretch({ closedAt: new Date(AT + seconds(40)).toISOString() });

    expect(await queued(keep)).toMatchObject([{ kind: 'time', ranSeconds: 40, madeAt: AT + seconds(40) }]);

    await keep.openStretch('AAA', 'AAA-2');
    clock.at += seconds(30);
    await keep.endStretch({ closedAt: new Date(clock.at + seconds(500)).toISOString() });

    expect((await queued(keep))[1]).toMatchObject({ ranSeconds: 30, madeAt: clock.at });
  });

  it('finds the open stretch again after the database is opened afresh', async () => {
    const phone = await aPhone();
    await phone.keep.openStretch('AAA', 'AAA-1');

    expect(await another(phone).stretch()).toEqual({ list: 'AAA', todo: 'AAA-1', startedAt: AT, banked: 0 });
  });

  it('makes one change of two ends, as two tabs make', async () => {
    const phone = await aPhone();
    await phone.keep.openStretch('AAA', 'AAA-1');
    phone.clock.at += seconds(30);

    await Promise.all([phone.keep.endStretch(), another(phone).endStretch()]);

    expect(await queued(phone.keep)).toHaveLength(1);
  });

  it('resolves a todo made here, by the id of its make', async () => {
    const { keep, clock } = await aPhone();
    await keep.change({ kind: 'make', list: 'AAA', fields: { title: 'New' } });
    const made = (await queued(keep))[0].id;

    await keep.openStretch('AAA', made);
    clock.at += seconds(30);
    await keep.endStretch();

    expect((await queued(keep))[1]).toMatchObject({ kind: 'time', todo: made, list: 'AAA', ranSeconds: 30 });
  });

  it('clears the stretch and queues nothing where no list holds the todo any more', async () => {
    const { keep, hatch, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    hatch.drop('AAA');
    await keep.refresh();
    clock.at += seconds(30);

    await expect(keep.endStretch()).resolves.toBeUndefined();

    expect(await keep.stretch()).toBeUndefined();
    expect(await queued(keep)).toEqual([]);
  });

  it('refuses to open on a todo the phone does not hold, and leaves the open stretch alone', async () => {
    const { keep } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');

    await expect(keep.openStretch('AAA', 'NOPE-1')).rejects.toThrow('NOPE-1');

    expect((await keep.stretch())?.todo).toBe('AAA-1');
  });

  it('counts at once: the todo’s total, the waiting changes, and a mark of “timed”', async () => {
    const { keep, clock } = await aPhone();
    const before = keep.version();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(90);
    await keep.endStretch();

    expect(keep.version()).toBeGreaterThan(before);
    expect((await shownTodo(keep, 'AAA-1')).countedSeconds).toBe(90);
    expect(await keep.waitingCount()).toBe(1);
    expect(await keep.waitingOn('AAA-1')).toEqual({ count: 1, latest: { what: 'timed', at: clock.at } });
  });

  it('is replaced by Hatch’s own sum on the next refresh', async () => {
    const { keep, hatch, clock } = await aPhone(false);
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(90);
    await keep.endStretch();
    await keep.sendFirst();
    expect(await keep.waitingCount()).toBe(0);

    const answer = hatch.state.fulls.get('AAA')!;
    hatch.state.fulls.set('AAA', { ...answer, mark: 'a2', open: answer.open.map((one) => (one.key === 'AAA-1' ? { ...one, countedSeconds: 700 } : one)) });
    await keep.refresh();

    expect((await shownTodo(keep, 'AAA-1')).countedSeconds).toBe(700);
  });

  it('counts an open stretch of ten seconds or more as one change waiting, and does not end it', async () => {
    const { keep, clock } = await aPhone();
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(9);

    expect((await keep.leaving()).waiting).toBe(0);

    clock.at += seconds(1);
    expect((await keep.leaving()).waiting).toBe(1);
    expect(await keep.stretch()).toBeDefined();
    expect(await queued(keep)).toEqual([]);

    await keep.change({ kind: 'comment', todo: 'AAA-2', body: 'one' });
    expect((await keep.leaving()).waiting).toBe(2);
  });

  it('is ended and posted by sending first', async () => {
    const { keep, hatch, clock } = await aPhone(false);
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(30);

    expect(await keep.sendFirst()).toEqual({ waiting: 0, aside: 0 });

    const sent = hatch.changes.posts.flat();
    expect(sent).toEqual([
      expect.objectContaining({ kind: 'time', todo: 'AAA-1', startedAt: new Date(AT).toISOString(), ranSeconds: 30, happenedAt: new Date(clock.at).toISOString() }),
    ]);
    expect(sent[0]).not.toHaveProperty('list');
    expect(sent[0]).not.toHaveProperty('countedSeconds');
    expect(await keep.stretch()).toBeUndefined();
  });

  it('is ended before signing out, and the sign-out goes on', async () => {
    const { keep, hatch, clock, session } = await aPhone(false);
    await keep.openStretch('AAA', 'AAA-1');
    clock.at += seconds(30);

    await expect(keep.signOut()).resolves.toBe('signed-out');

    expect(readMarker(session)).toBe('done');
    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
  });

  it('holds no stretch for another person', async () => {
    const phone = await aPhone();
    await phone.keep.openStretch('AAA', 'AAA-1');
    phone.hatch.state.me = { kind: 'person', name: 'Susan' };
    const stranger = createKeep({ fetch: phone.hatch.fetch, indexedDB: phone.factory, session: fakeSession(), now: () => new Date(phone.clock.at), wait: () => new Promise(() => {}) });
    const stop = stranger.start(aPage().page);
    await vi.waitFor(() => expect(stranger.stranger()).not.toBeNull());

    expect(await stranger.stretch()).toBeUndefined();
    await expect(stranger.openStretch('AAA', 'AAA-2')).rejects.toThrow();
    await expect(stranger.endStretch()).rejects.toThrow();
    stop();
  });

  describe('a stretch that ran long', () => {
    const LONG = 2 * 60 * 60;

    it('is owed rather than queued, past two hours, and blocks the next from opening', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);

      await keep.openStretch('AAA', 'AAA-2');

      expect(await queued(keep)).toEqual([]);
      expect(await keep.stretch()).toBeUndefined();
      const [first] = await keep.owed();
      expect(first).toMatchObject({ list: 'AAA', todo: 'AAA-1', title: 'One', startedAt: AT, endedAt: AT + seconds(LONG + 10), ranSeconds: LONG + 10 });
    });

    it('does not ask at exactly two hours', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG);
      await keep.endStretch();

      expect(await keep.owed()).toEqual([]);
      expect((await queued(keep))[0]).toMatchObject({ kind: 'time', ranSeconds: LONG });
    });

    it('is owed by a pause too, and the sitting banks nothing until it is answered', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 30);

      expect(await keep.pauseStretch()).toBe(0);

      expect(await queued(keep)).toEqual([]);
      expect(await keep.owed()).toHaveLength(1);
    });

    it('starts lastActiveAt at the stretch’s own start where nothing touched it', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);
      await keep.endStretch();

      expect((await keep.owed())[0].lastActiveAt).toBe(AT);
    });

    it('a pause is itself a moment touched, so its lastActiveAt is the pause itself', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);

      await keep.pauseStretch();

      expect((await keep.owed())[0].lastActiveAt).toBe(clock.at);
    });

    it('touchStretch moves lastActiveAt to now, and does nothing with none open', async () => {
      const { keep, clock } = await aPhone();
      await expect(keep.touchStretch()).resolves.toBeUndefined();

      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(90);
      await keep.touchStretch();
      clock.at += seconds(LONG - 90 + 10);
      await keep.endStretch();

      expect((await keep.owed())[0].lastActiveAt).toBe(AT + seconds(90));
    });

    it('refuses to open while one is owed, even on another todo', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);
      await keep.endStretch();

      await keep.openStretch('AAA', 'AAA-2');

      expect(await keep.stretch()).toBeUndefined();
      expect(await keep.owed()).toHaveLength(1);
    });

    it('drops an owed stretch whose todo no list holds any more', async () => {
      const { keep, hatch, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);
      await keep.endStretch();
      hatch.drop('AAA');
      await keep.refresh();

      expect(await keep.owed()).toEqual([]);
    });

    describe('answerOwed', () => {
      async function owing() {
        const phone = await aPhone();
        await phone.keep.openStretch('AAA', 'AAA-1');
        phone.clock.at += seconds(LONG + 100);
        await phone.keep.endStretch();
        const [row] = await phone.keep.owed();
        return { ...phone, row };
      }

      it('queues the whole stretch for all', async () => {
        const { keep, row } = await owing();

        await keep.answerOwed(row.id, { kind: 'all' });

        expect(await keep.owed()).toEqual([]);
        expect(await queued(keep)).toMatchObject([{ kind: 'time', todo: 'AAA-1', ranSeconds: LONG + 100 }]);
        expect((await queued(keep))[0]).not.toHaveProperty('countedSeconds');
      });

      it('queues nothing for none', async () => {
        const { keep, row } = await owing();

        await keep.answerOwed(row.id, { kind: 'none' });

        expect(await keep.owed()).toEqual([]);
        expect(await queued(keep)).toEqual([]);
      });

      it('queues what counts up to the time named, for until', async () => {
        const { keep, row } = await owing();

        await keep.answerOwed(row.id, { kind: 'until', at: row.startedAt + seconds(90) });

        expect(await queued(keep)).toMatchObject([{ kind: 'time', todo: 'AAA-1', ranSeconds: LONG + 100, countedSeconds: 90 }]);
      });

      it('finds nothing the second time, as two windows may answer it', async () => {
        const { keep, row } = await owing();
        await keep.answerOwed(row.id, { kind: 'all' });
        const before = await queued(keep);

        await keep.answerOwed(row.id, { kind: 'none' });

        expect(await queued(keep)).toEqual(before);
      });

      it('opens the next stretch again once answered', async () => {
        const { keep, row, clock } = await owing();
        await keep.answerOwed(row.id, { kind: 'all' });

        await keep.openStretch('AAA', 'AAA-2');

        expect((await keep.stretch())?.todo).toBe('AAA-2');
        expect((await keep.stretch())?.startedAt).toBe(clock.at);
      });
    });

    it('counts as waiting when signing out, and is never sent unanswered', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);

      expect((await keep.leaving()).waiting).toBe(1);
      expect(await keep.sendFirst()).toEqual({ waiting: 1, aside: 0 });
      expect(await keep.owed()).toHaveLength(1);
    });

    it('is found again after the database is opened afresh', async () => {
      const phone = await aPhone();
      await phone.keep.openStretch('AAA', 'AAA-1');
      phone.clock.at += seconds(LONG + 10);
      await phone.keep.endStretch();

      expect(await another(phone).owed()).toHaveLength(1);
    });
  });
});

describe('the meeting kept on the phone', () => {
  /** A sender that never gets the lock, so what is queued stays queued. */
  const NO_LOCKS: Locks = {
    request: (async (_name: string, _options: unknown, callback: (lock: null) => unknown) => callback(null)) as Locks['request'],
  };
  const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

  async function aPhone() {
    let made = 0;
    const phone = setup({ newId: () => id(++made), locks: NO_LOCKS });
    phone.hatch.hold('AAA', 'a1', ['One', 'Two']);
    phone.hatch.hold('BBB', 'b1', ['Three']);
    await phone.keep.refresh();
    return phone;
  }

  const another = (phone: Awaited<ReturnType<typeof aPhone>>) =>
    createKeep({ fetch: phone.hatch.fetch, indexedDB: phone.factory, session: phone.session, now: () => new Date(phone.clock.at), locks: NO_LOCKS });

  it('holds no meeting until one is started', async () => {
    const { keep } = await aPhone();

    expect(await keep.meeting()).toBeUndefined();
  });

  it('starts a meeting on a list, named and timed, with nobody in it', async () => {
    const { keep } = await aPhone();

    await keep.startMeeting('AAA', '  Fernhill weekly ');

    expect(await keep.meeting()).toEqual({ list: 'AAA', name: 'Fernhill weekly', startedAt: AT, people: [], asking: null, notes: [] });
  });

  it('refuses a blank name, a name over the most, and a list the phone does not hold', async () => {
    const { keep } = await aPhone();

    await expect(keep.startMeeting('AAA', '   ')).rejects.toThrow();
    await expect(keep.startMeeting('AAA', 'x'.repeat(201))).rejects.toThrow();
    await expect(keep.startMeeting('NOPE', 'Weekly')).rejects.toThrow();
    expect(await keep.meeting()).toBeUndefined();
  });

  it('refuses a second meeting unless it replaces the first', async () => {
    const { keep } = await aPhone();
    await keep.startMeeting('AAA', 'First');

    await expect(keep.startMeeting('BBB', 'Second')).rejects.toThrow();
    expect((await keep.meeting())?.name).toBe('First');

    await keep.startMeeting('BBB', 'Second', { replace: true });
    expect(await keep.meeting()).toMatchObject({ list: 'BBB', name: 'Second', notes: [] });
  });

  it('adds a person who then asks, and tapping them again chooses nobody', async () => {
    const { keep } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');

    await keep.addPerson({ name: 'Dana', personId: 'p1' });
    await keep.addPerson({ name: 'Theo' });
    expect(await keep.meeting()).toMatchObject({ people: [{ name: 'Dana', personId: 'p1' }, { name: 'Theo' }], asking: 'Theo' });

    await keep.chooseAsker('Dana');
    expect((await keep.meeting())?.asking).toBe('Dana');
    await keep.chooseAsker('Dana');
    expect((await keep.meeting())?.asking).toBeNull();
  });

  it('makes a todo and notes it on the meeting in one move, queued as a make by the same id', async () => {
    const { keep, clock } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');
    clock.at += 90_000;

    const made = await keep.makeInMeeting({ title: 'Order seed', source: { kind: 'meeting', name: 'Weekly' }, askedBy: { name: 'Dana' } });

    const waiting = await keep.readChanges();
    expect(waiting).toHaveLength(1);
    expect(waiting[0]).toMatchObject({ kind: 'make', id: made.id, list: 'AAA', madeAt: clock.at, fields: { title: 'Order seed', source: { kind: 'meeting', name: 'Weekly' }, askedBy: { name: 'Dana' } } });
    expect((await keep.meeting())?.notes).toEqual([{ id: made.id, at: clock.at, title: 'Order seed' }]);
    // The todo is on the list at once, from the phone's own copy, carrying where it came from.
    const todos = (await keep.shownList('AAA'))!.full.open;
    expect(todos.find((todo) => todo.key === made.id)).toMatchObject({ title: 'Order seed', source: { kind: 'meeting', name: 'Weekly' }, madeHere: true });
  });

  it('counts a todo as asked again and notes it on the meeting in one move, queued as a repeat comment by the same id', async () => {
    const { keep, clock } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');
    clock.at += 60_000;

    const counted = await keep.countInMeeting({ todo: 'AAA-1', title: 'One again', repeat: { askedBy: { name: 'Dana' }, meeting: 'Weekly' } });

    const waiting = await keep.readChanges();
    expect(waiting).toHaveLength(1);
    expect(waiting[0]).toMatchObject({ kind: 'comment', id: counted.id, list: 'AAA', madeAt: clock.at, todo: 'AAA-1', body: 'Asked again by Dana in Weekly.', repeat: { askedBy: { name: 'Dana' }, meeting: 'Weekly' } });
    expect((await keep.meeting())?.notes).toEqual([{ id: counted.id, at: clock.at, title: 'One again', again: { todo: 'AAA-1' } }]);
    const todo = (await keep.shownList('AAA'))!.full.open.find((one) => one.key === 'AAA-1')!;
    expect(todo.comments.at(-1)).toMatchObject({ kind: 'repeat', body: 'Asked again by Dana in Weekly.' });
  });

  it('queues a review’s drop and give against a todo not yet sent, by the id of its make, stamped when each was written', async () => {
    const { keep, clock } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');
    const dropped = await keep.makeInMeeting({ title: 'Order seed' });
    const given = await keep.makeInMeeting({ title: 'Call Omar' });
    const wrote = clock.at;

    // A review done a day later, with no signal: each change carries the moment it was written, so it lands on its own day.
    clock.at += 24 * 60 * 60 * 1000;
    await keep.change({ kind: 'state', todo: dropped.id, state: 'dropped' });
    await keep.change({ kind: 'assign', todo: given.id, assignee: { kind: 'person', id: 'p2' } });

    const waiting = await keep.readChanges();
    expect(waiting.map((one) => one.kind)).toEqual(['make', 'make', 'state', 'assign']);
    expect(waiting[2]).toMatchObject({ kind: 'state', todo: dropped.id, state: 'dropped', madeAt: clock.at });
    expect(waiting[3]).toMatchObject({ kind: 'assign', todo: given.id, assignee: { kind: 'person', id: 'p2' }, madeAt: clock.at });
    expect(waiting[0]).toMatchObject({ madeAt: wrote });

    // A drop queued stays at its time, however long it waits to be sent.
    const at = waiting[2].madeAt;
    clock.at += 24 * 60 * 60 * 1000;
    expect((await keep.readChanges())[2].madeAt).toBe(at);

    const todos = (await keep.shownList('AAA'))!.full;
    expect(todos.closed.find((todo) => todo.key === dropped.id)).toMatchObject({ state: 'dropped' });
    expect(todos.open.find((todo) => todo.key === given.id)?.assignee).toMatchObject({ kind: 'person', id: 'p2' });
  });

  it('counts nothing where no meeting runs, or the todo is not held', async () => {
    const { keep } = await aPhone();
    await expect(keep.countInMeeting({ todo: 'AAA-1', title: 'x', repeat: {} })).rejects.toThrow();

    await keep.startMeeting('AAA', 'Weekly');
    await expect(keep.countInMeeting({ todo: 'gone', title: 'x', repeat: {} })).rejects.toThrow();

    expect(await keep.readChanges()).toEqual([]);
    expect((await keep.meeting())?.notes).toEqual([]);
  });

  it('keeps neither the todo nor the note where the phone no longer holds the list', async () => {
    const { keep, hatch } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');
    hatch.drop('AAA');
    await keep.refresh();

    await expect(keep.makeInMeeting({ title: 'Order seed' })).rejects.toThrow();

    expect(await keep.readChanges()).toEqual([]);
    expect((await keep.meeting())?.notes).toEqual([]);
  });

  it('makes nothing where no meeting runs', async () => {
    const { keep } = await aPhone();

    await expect(keep.makeInMeeting({ title: 'Order seed' })).rejects.toThrow();
    expect(await keep.readChanges()).toEqual([]);
  });

  it('finds the meeting again after the database is opened afresh', async () => {
    const phone = await aPhone();
    await phone.keep.startMeeting('AAA', 'Weekly');
    await phone.keep.addPerson({ name: 'Dana' });
    await phone.keep.makeInMeeting({ title: 'Order seed' });

    const later = await another(phone).meeting();

    expect(later).toMatchObject({ list: 'AAA', name: 'Weekly', asking: 'Dana', people: [{ name: 'Dana' }], notes: [{ title: 'Order seed' }] });
  });

  it('ends the meeting and leaves its todos where they were made', async () => {
    const { keep } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');
    await keep.makeInMeeting({ title: 'Order seed' });

    await keep.endMeeting();

    expect(await keep.meeting()).toBeUndefined();
    expect(await keep.readChanges()).toHaveLength(1);
    expect((await keep.shownList('AAA'))!.full.open.map((todo) => todo.title)).toContain('Order seed');
  });

  it('ends once where two windows end it', async () => {
    const phone = await aPhone();
    await phone.keep.startMeeting('AAA', 'Weekly');

    await expect(Promise.all([phone.keep.endMeeting(), another(phone).endMeeting()])).resolves.toBeDefined();

    expect(await phone.keep.meeting()).toBeUndefined();
  });

  it('tells screens when the meeting moves', async () => {
    const { keep } = await aPhone();
    const before = keep.version();

    await keep.startMeeting('AAA', 'Weekly');
    const started = keep.version();
    await keep.addPerson({ name: 'Dana' });

    expect(started).toBeGreaterThan(before);
    expect(keep.version()).toBeGreaterThan(started);
  });

  it('is gone with the phone’s copy when the person signs out', async () => {
    const { keep } = await aPhone();
    await keep.startMeeting('AAA', 'Weekly');

    await keep.signOut();
    const phone = await aPhone();

    expect(await phone.keep.meeting()).toBeUndefined();
  });

  it('holds no meeting for another person', async () => {
    const phone = await aPhone();
    await phone.keep.startMeeting('AAA', 'Weekly');
    phone.hatch.state.me = { kind: 'person', name: 'Susan' };
    const stranger = createKeep({ fetch: phone.hatch.fetch, indexedDB: phone.factory, session: fakeSession(), now: () => new Date(phone.clock.at), wait: () => new Promise(() => {}) });
    const stop = stranger.start(aPage().page);
    await vi.waitFor(() => expect(stranger.stranger()).not.toBeNull());

    expect(await stranger.meeting()).toBeUndefined();
    await expect(stranger.startMeeting('AAA', 'Another', { replace: true })).rejects.toThrow();
    await expect(stranger.makeInMeeting({ title: 'x' })).rejects.toThrow();
    await expect(stranger.endMeeting()).rejects.toThrow();
    stop();
  });
});

describe('the projects a ticket can be filed into', () => {
  /** What `GET /api/projects` answers for one project, with the fields Peck keeps none of. */
  const project = (key: string, name: string, more: object = {}) => ({ id: 1, key, name, kind: 'board', issueCount: 12, repositories: [], members: [], ...more });

  it('is none until a refresh has read them', async () => {
    const { keep } = setup();

    expect(await keep.projects()).toBeUndefined();
  });

  it('keeps each as its key and name, and nothing else, in the order Hatch gave them', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.projects = [project('HA', 'Hatch'), project('AER', 'Aerie', { canApprove: true })];

    expect(await keep.refresh()).toBeNull();

    expect(await keep.projects()).toEqual([
      { key: 'HA', name: 'Hatch' },
      { key: 'AER', name: 'Aerie' },
    ]);
    const kept = await inspect();
    expect(kept.lists).toHaveLength(1);
  });

  it('leaves out a list, which cannot be filed into', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.projects = [project('HA', 'Hatch'), project('FERN', 'Chores', { kind: 'list' })];

    await keep.refresh();

    expect(await keep.projects()).toEqual([{ key: 'HA', name: 'Hatch' }]);
  });

  it('is refreshed with every refresh, so a project taken away is gone', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.projects = [project('HA', 'Hatch'), project('AER', 'Aerie')];
    await keep.refresh();

    hatch.state.projects = [project('HA', 'Hatch')];
    await keep.refresh();

    expect(await keep.projects()).toEqual([{ key: 'HA', name: 'Hatch' }]);
  });

  it('keeps an empty list where Hatch says there are none', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.projects = [project('HA', 'Hatch')];
    await keep.refresh();

    hatch.state.projects = [];
    await keep.refresh();

    expect(await keep.projects()).toEqual([]);
  });

  it.each([
    ['it fails to answer', () => hatchSays(500)],
    ['the signal is lost', () => Promise.reject(new TypeError('network error'))],
    ['the route is not there', () => hatchSays(404)],
    ['it answers something that is not a list', () => hatchSays(200, { projects: [] })],
    ['an item has no name', () => hatchSays(200, [{ key: 'HA' }])],
  ])('keeps the last list, and the refresh still commits, where %s', async (_, answer) => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.projects = [project('HA', 'Hatch')];
    await keep.refresh();

    hatch.state.broken.set('/api/projects', answer);
    hatch.hold('AAA', 'a2', ['Changed']);
    expect(await keep.refresh()).toBeNull();

    expect(await keep.projects()).toEqual([{ key: 'HA', name: 'Hatch' }]);
    expect((await inspect()).lists[0].mark).toBe('a2');
  });

  it('is none where the first read failed, and the refresh still commits', async () => {
    const { hatch, keep, inspect } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.broken.set('/api/projects', () => hatchSays(500));

    expect(await keep.refresh()).toBeNull();

    expect(await keep.projects()).toBeUndefined();
    expect((await inspect()).lists).toHaveLength(1);
  });

  it('is gone after signing out', async () => {
    const { hatch, keep, factory } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.projects = [project('HA', 'Hatch')];
    await keep.refresh();

    await keep.signOut();

    const fresh = createKeep({ fetch: hatch.fetch, indexedDB: factory, session: fakeSession(), now: () => new Date(AT) });
    expect(await fresh.projects()).toBeUndefined();
  });
});

describe('a ticket filed from a todo', () => {
  const rowOf = async (keep: Keep) => (await keep.shownList('AAA'))!.full.open.find((one) => one.key === 'AAA-1')!;

  it('shows the todo waiting on the new ticket, and no longer needing one, as soon as it is answered', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    // Hatch is down for the refresh that follows the send, so what shows is what the answer laid.
    await keep.refresh();
    const change = await keep.change({ kind: 'file', todo: 'AAA-1', project: 'HA', type: 'task', title: 'Mend the gate' });
    hatch.changes.answer(change.id, { outcome: 'written', key: 'HA-3300' });
    hatch.state.broken.set('/api/lists', () => hatchSays(500));

    await keep.sendFirst();

    const row = await rowOf(keep);
    expect(row.tickets.at(-1)).toEqual({ key: 'HA-3300', title: 'Mend the gate', column: '', landed: false, waits: true, linked: true });
    expect(row).not.toHaveProperty('filing');
    expect(row.needsTicket).toBe(false);
    expect(isWaiting(row)).toBe(true);
  });

  it('is followed by a refresh, which brings the column Hatch holds the ticket in', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    const change = await keep.change({ kind: 'file', todo: 'AAA-1', project: 'HA', type: 'task', title: 'Mend the gate' });
    hatch.changes.answer(change.id, { outcome: 'written', key: 'HA-3300' });
    const filed = { key: 'HA-3300', title: 'Mend the gate', column: 'To Do', landed: false, waits: true };
    const held = hatch.state.fulls.get('AAA')!;
    hatch.state.fulls.set('AAA', { ...held, mark: 'a2', open: held.open.map((one) => (one.key === 'AAA-1' ? { ...one, needsTicket: false, tickets: [...one.tickets, filed] } : one)) });
    const reads = hatch.callsTo('/api/lists/AAA/full').length;

    await keep.sendFirst();

    expect(hatch.callsTo('/api/lists/AAA/full').length).toBe(reads + 1);
    expect((await rowOf(keep)).tickets.at(-1)).toEqual(filed);
  });

  it('is back where it stood where Hatch refuses it, and needs a ticket again', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    const held = hatch.state.fulls.get('AAA')!;
    hatch.state.fulls.set('AAA', { ...held, open: held.open.map((one) => (one.key === 'AAA-1' ? { ...one, needsTicket: true } : one)) });
    await keep.refresh();
    const change = await keep.change({ kind: 'file', todo: 'AAA-1', project: 'HA', type: 'task', title: 'Mend the gate' });

    const waiting = (await keep.shownList('AAA'))!.full.open.find((one) => one.key === 'AAA-1')!;
    expect(waiting.filing).toEqual({ project: 'HA', type: 'task', title: 'Mend the gate' });
    expect(waiting.needsTicket).toBe(false);

    hatch.changes.answer(change.id, { outcome: 'refused', reason: 'No such project.' });
    await keep.sendFirst();

    const after = (await keep.shownList('AAA'))!.full.open.find((one) => one.key === 'AAA-1')!;
    expect(after).not.toHaveProperty('filing');
    expect(isWaiting(after)).toBe(false);
    expect(after.needsTicket).toBe(true);
    expect(after.tickets.map((ticket) => ticket.key)).toEqual(['HA-1']);
  });
});

describe('the tickets a month names', () => {
  const query = { month: '2026-11', offsetMinutes: 0 };
  const answered = { month: '2026-11', hidden: 1, tickets: [{ key: 'HA-1', title: 'One', type: 'Task', column: 'To Do', landed: false, days: ['2026-11-03'] }] };

  it('reads them from Hatch', async () => {
    const hatch = createHatch();
    const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => (String(input).startsWith('/api/me/work-sessions/tickets') ? hatchSays(200, answered) : hatch.fetch(input, init)));
    const keep = createKeep({ fetch, indexedDB: new IDBFactory(), session: fakeSession(), now: () => new Date(AT) });

    expect(await keep.readMonthTickets(query)).toEqual({ kind: 'ok', hidden: 1, tickets: answered.tickets });
    expect(keep.signedOut()).toBe(false);
  });

  it('marks the phone refused where Hatch answers 401', async () => {
    const keep = createKeep({ fetch: async () => hatchSays(401), indexedDB: new IDBFactory(), session: fakeSession(), now: () => new Date(AT) });

    expect(await keep.readMonthTickets(query)).toEqual({ kind: 'signed-out' });
    expect(keep.signedOut()).toBe(true);
  });

  it('answers failed, and asks nothing, for another person’s phone', async () => {
    const phone = setup();
    phone.hatch.hold('AAA', 'a1', ['One']);
    await phone.keep.refresh();
    phone.hatch.state.me = { kind: 'person', name: 'Susan' };
    const stranger = createKeep({ fetch: phone.hatch.fetch, indexedDB: phone.factory, session: fakeSession(), now: () => new Date(phone.clock.at), wait: () => new Promise(() => {}) });
    const stop = stranger.start(aPage().page);
    await vi.waitFor(() => expect(stranger.stranger()).not.toBeNull());
    const before = phone.hatch.fetch.mock.calls.length;

    expect(await stranger.readMonthTickets(query)).toEqual({ kind: 'failed' });
    expect(phone.hatch.fetch.mock.calls.length).toBe(before);
    stop();
  });
});
