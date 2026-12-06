import { IDBFactory } from 'fake-indexeddb';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { openKeepDb } from './db';
import { createKeep, REFRESH_EVERY_MS, type KeepPage } from './keep';
import { readMarker } from './signOut';
import { aSignInPage, createHatch, fakeSession, hatchSays } from './testKit';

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

/** A wait that ends only when the sender is told to stop, so a retrying sender holds its queue still. */
const waitForAbort = (_ms: number, signal: AbortSignal) =>
  new Promise<void>((_, reject) => signal.addEventListener('abort', () => reject(new Error('aborted'))));

function setup() {
  const hatch = createHatch();
  const factory = new IDBFactory();
  const session = fakeSession();
  const keep = createKeep({ fetch: hatch.fetch, indexedDB: factory, session, now: () => new Date(AT), wait: waitForAbort });
  /** What the phone holds, read the way a second window would. */
  const held = async () => {
    const db = await openKeepDb(factory);
    try {
      return { lists: await db.readLists(), changes: await db.readChanges(), held: await db.readHeld() };
    } finally {
      db.close();
    }
  };
  return { hatch, factory, session, keep, held };
}

const refuse = (hatch: ReturnType<typeof createHatch>, ...paths: string[]) => {
  for (const path of paths) hatch.state.broken.set(path, () => hatchSays(401));
};

/** A phone that has been filled for Mary, with one change waiting that Hatch has not been sent. */
async function aPhoneWithAChange() {
  const world = setup();
  world.hatch.hold('AAA', 'a1');
  await world.keep.refresh();
  // The post never reaches Hatch, so the change waits.
  world.hatch.state.broken.set('/api/todos/changes', () => Promise.reject(new TypeError('network error')));
  await world.keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
  // The sender has tried and is holding the change to try again, so Hatch has not been sent it.
  await vi.waitFor(() => expect(world.keep.sendState().state).toBe('waiting'));
  world.hatch.state.broken.delete('/api/todos/changes');
  return world;
}

describe('a 401 from Hatch', () => {
  it('on a send keeps the queue and the copy, and puts Peck in the signed-out state', async () => {
    const { hatch, keep, held } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    refuse(hatch, '/api/todos/changes');

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    await vi.waitFor(() => expect(keep.signedOut()).toBe(true));

    const phone = await held();
    expect(phone.changes).toHaveLength(1);
    expect(phone.held.aside).toHaveLength(0);
    expect(phone.lists.map((row) => row.key)).toEqual(['AAA']);
    expect((await keep.shownLists()).map((list) => list.key)).toEqual(['AAA']);
  });

  it('on a get keeps the queue and the copy, and puts Peck in the signed-out state', async () => {
    const { hatch, keep, held } = await aPhoneWithAChange();
    refuse(hatch, '/api/lists');

    expect(await keep.refresh()).toBe('signed-out');

    expect(keep.signedOut()).toBe(true);
    expect(keep.status().failure).toBe('signed-out');
    const phone = await held();
    expect(phone.changes).toHaveLength(1);
    expect(phone.lists.map((row) => row.key)).toEqual(['AAA']);
  });

  it('is the same for a 403 saying the person is waiting for approval', async () => {
    const { hatch, keep, held } = await aPhoneWithAChange();
    hatch.state.broken.set('/api/lists', () => hatchSays(403, { error: 'pending_approval' }));

    expect(await keep.refresh()).toBe('signed-out');

    expect(keep.signedOut()).toBe(true);
    expect((await held()).changes).toHaveLength(1);
  });

  it('is the same for a send answered with that 403', async () => {
    const { hatch, keep, held } = setup();
    hatch.hold('AAA', 'a1');
    await keep.refresh();
    hatch.state.broken.set('/api/todos/changes', () => hatchSays(403, { error: 'pending_approval' }));

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    await vi.waitFor(() => expect(keep.signedOut()).toBe(true));

    expect((await held()).changes).toHaveLength(1);
  });

  it('is not what a plain 403 is: that is Hatch failing for one route', async () => {
    const { hatch, keep } = await aPhoneWithAChange();
    hatch.state.broken.set('/api/lists', () => hatchSays(403, { error: 'not_admin' }));

    expect(await keep.refresh()).toBe('hatch-failing');

    expect(keep.signedOut()).toBe(false);
  });

  it('is not what a Wi-Fi sign-in page is: that is no signal', async () => {
    const { hatch, keep } = await aPhoneWithAChange();
    hatch.state.broken.set('/api/lists', aSignInPage);

    expect(await keep.refresh()).toBe('no-signal');

    expect(keep.signedOut()).toBe(false);
  });

  it('never clears the database, whatever came back', async () => {
    const { hatch, keep, factory, session } = await aPhoneWithAChange();
    refuse(hatch, '/api/lists', '/api/me');

    await keep.refresh();

    expect(await factory.databases()).toHaveLength(1);
    expect(readMarker(session)).toBe('none');
  });

  it('tells every screen, so the strip can say so', async () => {
    const { hatch, keep } = await aPhoneWithAChange();
    const heard = vi.fn();
    keep.subscribe(heard);
    refuse(hatch, '/api/lists');

    await keep.refresh();

    expect(heard).toHaveBeenCalled();
    expect(keep.signedOut()).toBe(true);
  });
});

describe('signed out', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  const settle = () => new Promise((resolve) => setTimeout(resolve, 30));

  /** Mary's phone after Hatch has refused it: a change was sent and answered 401, so it waits with the copy. */
  async function signedOut() {
    const world = setup();
    world.hatch.hold('AAA', 'a1');
    await world.keep.refresh();
    refuse(world.hatch, '/api/lists', '/api/todos/changes', '/api/me');
    await world.keep.change({ kind: 'comment', todo: 'AAA-1', body: 'one' });
    await vi.waitFor(() => expect(world.keep.signedOut()).toBe(true));
    // Let the sender finish, so nothing is left running from before.
    await settle();
    world.hatch.calls.length = 0;
    return world;
  }

  it('asks Hatch who is there, and does nothing else, when the phone looks, comes back or has signal', async () => {
    const { hatch, keep } = await signedOut();
    const { page, window, document } = aPage();
    const stop = keep.start(page);
    await settle();
    expect(hatch.callsTo('/api/me').length).toBeGreaterThan(0);

    window.dispatchEvent(new Event('online'));
    document.dispatchEvent(new Event('visibilitychange'));
    vi.advanceTimersByTime(REFRESH_EVERY_MS);
    await settle();

    expect(hatch.callsTo('/api/lists')).toEqual([]);
    expect(hatch.callsTo('/api/todos/changes')).toEqual([]);
    expect(hatch.callsTo('/api/lists/AAA/full')).toEqual([]);
    expect(hatch.calls.every((call) => call.path === '/api/me')).toBe(true);
    stop();
  });

  it('still takes a change, which joins the queue and goes nowhere', async () => {
    const { hatch, keep, held } = await signedOut();

    await keep.change({ kind: 'comment', todo: 'AAA-1', body: 'two' });
    await settle();

    expect((await held()).changes).toHaveLength(2);
    expect(hatch.callsTo('/api/todos/changes')).toEqual([]);
    expect(keep.signedOut()).toBe(true);
  });

  it('still shows the copy', async () => {
    const { keep } = await signedOut();

    expect((await keep.shownLists()).map((list) => list.key)).toEqual(['AAA']);
    expect(await keep.waitingCount()).toBe(1);
  });

  it('sends the queue once Hatch names the same person again, and is signed out no longer', async () => {
    const { hatch, keep, held } = await signedOut();
    const { page, window } = aPage();
    const stop = keep.start(page);
    await settle();
    expect(keep.signedOut()).toBe(true);

    hatch.state.broken.clear();
    window.dispatchEvent(new Event('online'));

    await vi.waitFor(async () => expect((await held()).changes).toHaveLength(0));
    expect(hatch.changes.posts).toHaveLength(1);
    expect(keep.signedOut()).toBe(false);
    stop();
  });

  it('lasts through any number of launches: a new keep on the same phone still has the queue and the copy', async () => {
    const { hatch, factory, keep } = await signedOut();

    for (let launch = 0; launch < 3; launch++) {
      const later = createKeep({ fetch: hatch.fetch, indexedDB: factory, session: fakeSession(), now: () => new Date(AT), wait: waitForAbort });
      const { page } = aPage();
      const stop = later.start(page);
      await settle();
      expect(later.signedOut()).toBe(true);
      expect(await later.waitingCount()).toBe(1);
      expect((await later.shownLists()).map((list) => list.key)).toEqual(['AAA']);
      stop();
    }
    expect(keep.signedOut()).toBe(true);
    expect(hatch.changes.posts).toHaveLength(0);
  });
});

describe('somebody else signed in', () => {
  const settle = () => new Promise((resolve) => setTimeout(resolve, 30));

  /** Mary's phone, with a change waiting and a second one set aside, and Susan signed in. */
  async function aStranger() {
    const world = await aPhoneWithAChange();
    const db = await openKeepDb(world.factory);
    await db.settle(() => ({
      deleteSeqs: [],
      deleteAsideIds: [],
      lists: [],
      changes: [],
      aside: [
        {
          id: 'set-aside',
          seq: 99,
          change: { seq: 99, id: 'set-aside', madeAt: 0, list: 'AAA', kind: 'comment', todo: 'AAA-1', body: 'x' },
          why: { kind: 'refused', reason: 'no' },
          at: 0,
        },
      ],
    }));
    db.close();
    world.hatch.state.me = { kind: 'person', name: 'Susan' };
    world.hatch.calls.length = 0;
    world.hatch.changes.posts.length = 0;
    return world;
  }

  /** Susan opens Peck on Mary's phone: a new launch, on the same database. */
  async function met() {
    const world = await aStranger();
    const keep = createKeep({ fetch: world.hatch.fetch, indexedDB: world.factory, session: world.session, now: () => new Date(AT), wait: waitForAbort });
    const { page } = aPage();
    const stop = keep.start(page);
    await vi.waitFor(() => expect(keep.stranger()).not.toBeNull());
    return { ...world, keep, stop };
  }

  it('holds whose lists the phone has, who is here, and how many of the first person’s changes were never sent', async () => {
    const { keep, stop } = await met();

    expect(keep.stranger()).toEqual({ owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 });
    stop();
  });

  it('sends nothing, and refreshes nothing, under the other name', async () => {
    const { hatch, keep, stop } = await met();
    const { page, window } = aPage();
    const again = keep.start(page);

    window.dispatchEvent(new Event('online'));
    await settle();
    await keep.refresh();

    expect(hatch.changes.posts).toEqual([]);
    expect(hatch.callsTo('/api/lists')).toEqual([]);
    again();
    stop();
  });

  it('shows no lists, and no changes', async () => {
    const { keep, stop } = await met();

    expect(await keep.shownLists()).toEqual([]);
    expect(await keep.shownList('AAA')).toBeUndefined();
    expect(await keep.readChanges()).toEqual([]);
    expect(await keep.readAside()).toEqual([]);
    stop();
  });

  it('refuses a change, and writes nothing', async () => {
    const { keep, held, stop } = await met();

    await expect(keep.change({ kind: 'comment', todo: 'AAA-1', body: 'mine' })).rejects.toThrow();

    expect((await held()).changes).toHaveLength(1);
    stop();
  });

  it('stops a sender that was retrying when signal returns to somebody else, and posts nothing for them', async () => {
    const { hatch, keep, held } = await aPhoneWithAChange();
    const { page, window } = aPage();
    const stop = keep.start(page);
    await settle();
    hatch.changes.posts.length = 0;
    hatch.state.me = { kind: 'person', name: 'Susan' };

    window.dispatchEvent(new Event('online'));

    await vi.waitFor(() => expect(keep.stranger()).not.toBeNull());
    expect(hatch.changes.posts).toEqual([]);
    expect((await held()).changes).toHaveLength(1);
    stop();
  });

  it('goes on as usual where the person is the one the phone belongs to', async () => {
    const { hatch, factory, session, held } = await aPhoneWithAChange();
    const keep = createKeep({ fetch: hatch.fetch, indexedDB: factory, session, now: () => new Date(AT), wait: waitForAbort });
    const { page } = aPage();

    const stop = keep.start(page);
    await vi.waitFor(async () => expect((await held()).changes).toHaveLength(0));

    expect(keep.stranger()).toBeNull();
    expect(hatch.changes.posts).toHaveLength(1);
    stop();
  });

  it('goes on where the phone has no owner yet', async () => {
    const { hatch, keep } = setup();
    hatch.hold('AAA', 'a1');
    hatch.state.me = { kind: 'person', name: 'Susan' };
    const { page } = aPage();

    const stop = keep.start(page);
    await vi.waitFor(async () => expect(await keep.readLists()).toHaveLength(1));

    expect(keep.stranger()).toBeNull();
    stop();
  });

  it('on “clear them and carry on”, clears the database, and nothing of Mary’s is left to send', async () => {
    const { hatch, factory, keep, stop } = await met();

    expect(await keep.clearForNewPerson()).toBe(true);

    expect(await factory.databases()).toEqual([]);
    expect(hatch.changes.posts).toEqual([]);
    stop();
  });

  it('on “sign out so Mary can sign in”, signs out of Hatch and keeps everything on the phone, with no marker', async () => {
    const { hatch, factory, keep, session, held, stop } = await met();

    expect(await keep.signOutForOwner()).toBe(true);

    expect(hatch.callsTo('/api/auth/sign-out')).toHaveLength(1);
    expect(readMarker(session)).toBe('none');
    expect(await factory.databases()).toHaveLength(1);
    const phone = await held();
    expect(phone.changes).toHaveLength(1);
    expect(phone.held.aside).toHaveLength(1);
    expect(phone.lists).toHaveLength(1);
    expect(hatch.changes.posts).toEqual([]);
    stop();
  });

  it('leaves the block up where Hatch cannot be told', async () => {
    const { hatch, keep, stop } = await met();
    hatch.state.broken.set('/api/auth/sign-out', aSignInPage);

    expect(await keep.signOutForOwner()).toBe(false);

    expect(keep.stranger()).not.toBeNull();
    stop();
  });
});
