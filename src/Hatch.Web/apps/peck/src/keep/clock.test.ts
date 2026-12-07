import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it } from 'vitest';
import { openKeepDb } from './db';
import { createKeep, type Keep } from './keep';
import type { Locks } from './send';
import { createHatch, fakeSession } from './testKit';

const AT = Date.UTC(2026, 11, 5, 9, 14);
const seconds = (n: number) => n * 1000;
const LONG = 2 * 60 * 60;

/** A sender that never gets the lock, so what is queued stays queued. */
const NO_LOCKS: Locks = {
  request: (async (_name: string, _options: unknown, callback: (lock: null) => unknown) => callback(null)) as Locks['request'],
};

async function aPhone(sends = false) {
  let made = 0;
  const hatch = createHatch();
  const factory = new IDBFactory();
  const clock = { at: AT };
  const keep = createKeep({
    fetch: hatch.fetch,
    indexedDB: factory,
    session: fakeSession(),
    now: () => new Date(clock.at),
    newId: () => `00000000-0000-4000-8000-${String(++made).padStart(12, '0')}`,
    locks: sends ? undefined : NO_LOCKS,
  });
  hatch.hold('AAA', 'a1', ['One', 'Two']);
  await keep.refresh();
  const meta = async () => {
    const db = await openKeepDb(factory);
    const value = await db.readMeta('clock');
    db.close();
    return value;
  };
  const says = (clockOn: boolean | unknown) => (hatch.state.me = { kind: 'person', name: 'Mary', clock: clockOn });
  return { hatch, factory, clock, keep, meta, says };
}

const kinds = (keep: Keep) => keep.readChanges().then((rows) => rows.map((row) => row.kind));

describe('the clock on the phone', () => {
  it('is on where the phone holds no value', async () => {
    const { keep, meta } = await aPhone();
    expect(await keep.clockOn()).toBe(true);
    expect(await meta()).toBeUndefined();
  });

  describe('turning it off', () => {
    it('keeps the setting and queues one clock change that names no todo', async () => {
      const { keep, meta } = await aPhone();
      await keep.setClock(false);

      expect(await keep.clockOn()).toBe(false);
      expect(await meta()).toEqual({ on: false });
      const [only, ...rest] = await keep.readChanges();
      expect(rest).toEqual([]);
      expect(only).toMatchObject({ kind: 'clock', on: false, list: '', madeAt: AT });
      expect(only).not.toHaveProperty('todo');
    });

    it('ends an open stretch into a time change queued before the clock change', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(65);

      await keep.setClock(false);

      expect(await kinds(keep)).toEqual(['time', 'clock']);
      const [time] = await keep.readChanges();
      expect(time).toMatchObject({ todo: 'AAA-1', ranSeconds: 65, madeAt: AT + seconds(65) });
      expect(await keep.stretch()).toBeUndefined();
    });

    it('owes a stretch that ran over two hours, and still queues the clock change', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(LONG + 10);

      await keep.setClock(false);

      expect(await kinds(keep)).toEqual(['clock']);
      expect(await keep.stretch()).toBeUndefined();
      const [owed] = await keep.owed();
      expect(owed).toMatchObject({ todo: 'AAA-1', ranSeconds: LONG + 10 });
    });

    it('drops a stretch under ten seconds, and queues only the clock change', async () => {
      const { keep, clock } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(3);
      await keep.setClock(false);
      expect(await kinds(keep)).toEqual(['clock']);
      expect(await keep.stretch()).toBeUndefined();
    });

    it('queues nothing when the clock is already off', async () => {
      const { keep } = await aPhone();
      await keep.setClock(false);
      await keep.setClock(false);
      expect(await kinds(keep)).toEqual(['clock']);
    });

    it('queues nothing when the clock is on and turned on', async () => {
      const { keep } = await aPhone();
      await keep.setClock(true);
      expect(await keep.readChanges()).toEqual([]);
    });
  });

  describe('turning it on', () => {
    it('queues one clock change and keeps the setting', async () => {
      const { keep, meta } = await aPhone();
      await keep.setClock(false);
      await keep.setClock(true);
      expect(await keep.clockOn()).toBe(true);
      expect(await meta()).toEqual({ on: true });
      const changes = await keep.readChanges();
      expect(changes.map((row) => (row.kind === 'clock' ? row.on : null))).toEqual([false, true]);
    });

    it('starts no stretch itself: focus does, as it does on opening', async () => {
      const { keep } = await aPhone();
      await keep.setClock(false);
      await keep.setClock(true);
      expect(await keep.stretch()).toBeUndefined();
    });
  });

  describe('opening a stretch with it off', () => {
    it('opens nothing, and does not throw', async () => {
      const { keep } = await aPhone();
      await keep.setClock(false);
      await keep.openStretch('AAA', 'AAA-1');
      expect(await keep.stretch()).toBeUndefined();
      expect(await kinds(keep)).toEqual(['clock']);
    });

    it('opens one again once it is on', async () => {
      const { keep } = await aPhone();
      await keep.setClock(false);
      await keep.setClock(true);
      await keep.openStretch('AAA', 'AAA-1');
      expect(await keep.stretch()).toMatchObject({ todo: 'AAA-1' });
    });
  });

  describe('a refresh', () => {
    it('takes the clock Hatch says where no clock change waits', async () => {
      const { keep, says } = await aPhone();
      says(false);
      await keep.refresh();
      expect(await keep.clockOn()).toBe(false);
      says(true);
      await keep.refresh();
      expect(await keep.clockOn()).toBe(true);
    });

    it('leaves the phone’s value where a clock change waits', async () => {
      const { keep, says } = await aPhone();
      await keep.setClock(false);
      says(true);
      await keep.refresh();
      expect(await keep.clockOn()).toBe(false);
    });

    it('leaves the queue alone', async () => {
      const { keep, says } = await aPhone();
      await keep.setClock(false);
      const before = await keep.readChanges();
      says(false);
      await keep.refresh();
      expect(await keep.readChanges()).toEqual(before);
    });

    it('leaves the phone’s value where Hatch sends no clock, or one that is not a boolean', async () => {
      const { keep, hatch, says } = await aPhone();
      says(false);
      await keep.refresh();
      hatch.state.me = { kind: 'person', name: 'Mary' };
      await keep.refresh();
      expect(await keep.clockOn()).toBe(false);
      says('yes');
      await keep.refresh();
      expect(await keep.clockOn()).toBe(false);
    });

    it('ends an open stretch where it takes clock: false, into a time change', async () => {
      const { keep, clock, says } = await aPhone();
      await keep.openStretch('AAA', 'AAA-1');
      clock.at += seconds(65);

      says(false);
      await keep.refresh();

      expect(await keep.stretch()).toBeUndefined();
      expect(await keep.readChanges()).toMatchObject([{ kind: 'time', todo: 'AAA-1', ranSeconds: 65 }]);
    });

    it('keeps the last value where the read of /api/me fails', async () => {
      const { keep, hatch, says } = await aPhone();
      says(false);
      await keep.refresh();
      hatch.state.answers.set('GET /api/me', async () => new Response('', { status: 500 }));
      // A 204 reads as nobody there; with an owner held it costs the refresh nothing.
      await expect(keep.refresh()).resolves.toBeNull();
      expect(await keep.clockOn()).toBe(false);
    });

    it('takes Hatch’s value after a refused clock change is set aside', async () => {
      const { keep, hatch, says } = await aPhone(true);
      // The first id this phone makes; the sender may take the change the moment it is queued.
      hatch.changes.answer('00000000-0000-4000-8000-000000000001', { outcome: 'refused', reason: 'Peck is off' });
      await keep.setClock(false);
      await keep.sendFirst();

      expect(await keep.readChanges()).toEqual([]);
      expect(await keep.readAside()).toMatchObject([{ why: { kind: 'refused' }, change: { kind: 'clock', on: false } }]);
      says(true);
      await keep.refresh();
      expect(await keep.clockOn()).toBe(true);
    });
  });
});
