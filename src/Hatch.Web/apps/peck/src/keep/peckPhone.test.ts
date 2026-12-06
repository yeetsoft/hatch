import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it } from 'vitest';
import { clearPeckDatabase, PECK_DB_NAME, unsentOnPhone } from '@hatch/ui/peckPhone';
import type { Aside, QueuedChange } from './changes';
import { openKeepDb, STEPS, type NewChange } from './db';

const AT = Date.UTC(2026, 11, 5, 9, 14);

const newChange = (n: number): NewChange => ({
  id: `id-${n}`,
  madeAt: AT,
  list: 'AAA',
  kind: 'edit',
  todo: 'AAA-1',
  fields: { title: { was: 'First', to: `Renamed ${n}` } },
});

const asideRow = (n: number, change: QueuedChange): Aside => ({
  id: `aside-${n}`,
  seq: n,
  change,
  why: { kind: 'refused', reason: 'no' },
  at: AT,
});

const names = async (factory: IDBFactory) => (await factory.databases()).map((db) => db.name);

/** A database made as an older Peck made it: the first two steps only, so `changes` and no `aside`. */
async function olderPeck(factory: IDBFactory, rows: number): Promise<void> {
  await new Promise<void>((resolve, reject) => {
    const request = factory.open(PECK_DB_NAME, 2);
    request.onupgradeneeded = () => {
      STEPS[0](request.result, request.transaction!);
      STEPS[1](request.result, request.transaction!);
    };
    request.onerror = () => reject(request.error);
    request.onsuccess = () => {
      const transaction = request.result.transaction('changes', 'readwrite');
      for (let n = 1; n <= rows; n++) transaction.objectStore('changes').add({ id: `old-${n}`, madeAt: AT, list: 'AAA', kind: 'edit' });
      transaction.oncomplete = () => {
        request.result.close();
        resolve();
      };
    };
  });
}

describe('unsentOnPhone', () => {
  it('answers 0 for a phone with no database, and leaves it without one', async () => {
    const factory = new IDBFactory();

    expect(await unsentOnPhone(factory)).toBe(0);
    expect(await names(factory)).not.toContain(PECK_DB_NAME);
  });

  it('answers 0 for a database holding nothing unsent', async () => {
    const factory = new IDBFactory();
    (await openKeepDb(factory)).close();

    expect(await unsentOnPhone(factory)).toBe(0);
  });

  it('counts the queue', async () => {
    const factory = new IDBFactory();
    const db = await openKeepDb(factory);
    await db.addChange(() => newChange(1));
    await db.addChange(() => newChange(2));
    db.close();

    expect(await unsentOnPhone(factory)).toBe(2);
  });

  it('counts what is set aside', async () => {
    const factory = new IDBFactory();
    const db = await openKeepDb(factory);
    const made = await db.addChange(() => newChange(1));
    await db.settle(() => ({ deleteSeqs: [made.seq], deleteAsideIds: [], aside: [asideRow(1, made)], lists: [], changes: [] }));
    db.close();

    expect(await unsentOnPhone(factory)).toBe(1);
  });

  it('counts both, added together', async () => {
    const factory = new IDBFactory();
    const db = await openKeepDb(factory);
    const first = await db.addChange(() => newChange(1));
    await db.addChange(() => newChange(2));
    await db.addChange(() => newChange(3));
    await db.settle(() => ({ deleteSeqs: [first.seq], deleteAsideIds: [], aside: [asideRow(1, first)], lists: [], changes: [] }));
    db.close();

    expect(await unsentOnPhone(factory)).toBe(3);
  });

  it('counts the queue of an older database that has no aside store', async () => {
    const factory = new IDBFactory();
    await olderPeck(factory, 2);

    expect(await unsentOnPhone(factory)).toBe(2);
  });

  it('does not upgrade the database it counts', async () => {
    const factory = new IDBFactory();
    await olderPeck(factory, 1);
    await unsentOnPhone(factory);

    const found = (await factory.databases()).find((db) => db.name === PECK_DB_NAME);
    expect(found?.version).toBe(2);
  });

  it('answers 0 when the factory throws', async () => {
    const broken = {
      open: () => {
        throw new Error('no storage');
      },
    } as unknown as IDBFactory;

    expect(await unsentOnPhone(broken)).toBe(0);
  });

  it('closes its connection, so the delete after it is not blocked', async () => {
    const factory = new IDBFactory();
    const db = await openKeepDb(factory);
    await db.addChange(() => newChange(1));
    db.close();
    await unsentOnPhone(factory);

    let blocked = false;
    await new Promise<void>((resolve, reject) => {
      const request = factory.deleteDatabase(PECK_DB_NAME);
      request.onblocked = () => (blocked = true);
      request.onsuccess = () => resolve();
      request.onerror = () => reject(request.error);
    });
    expect(blocked).toBe(false);
  });
});

describe('clearPeckDatabase', () => {
  it('removes the database', async () => {
    const factory = new IDBFactory();
    const db = await openKeepDb(factory);
    await db.addChange(() => newChange(1));
    db.close();

    await clearPeckDatabase(factory);

    expect(await names(factory)).not.toContain(PECK_DB_NAME);
    expect(await unsentOnPhone(factory)).toBe(0);
  });

  it('removes it with a Peck connection still open, which closes itself', async () => {
    const factory = new IDBFactory();
    let closed = false;
    const db = await openKeepDb(factory, STEPS, () => (closed = true));
    await db.addChange(() => newChange(1));

    await clearPeckDatabase(factory);

    expect(closed).toBe(true);
    expect(await names(factory)).not.toContain(PECK_DB_NAME);
  });

  it('resolves when there was nothing to remove', async () => {
    await expect(clearPeckDatabase(new IDBFactory())).resolves.toBeUndefined();
  });

  it('resolves when the delete is blocked, and rejects on an error', async () => {
    const blocked: Record<string, unknown> = {};
    const blocking = {
      deleteDatabase: () => {
        queueMicrotask(() => (blocked.onblocked as () => void)());
        return blocked;
      },
    };
    await expect(clearPeckDatabase(blocking as unknown as IDBFactory)).resolves.toBeUndefined();

    const failed: Record<string, unknown> = { error: new Error('refused') };
    const failing = {
      deleteDatabase: () => {
        queueMicrotask(() => (failed.onerror as () => void)());
        return failed;
      },
    };
    await expect(clearPeckDatabase(failing as unknown as IDBFactory)).rejects.toThrow('refused');
  });
});
