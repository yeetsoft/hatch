import type { KeptList, Owner, PersistAnswer } from './types';

export const DB_NAME = 'peck';

/**
 * `STEPS[n]` takes the database from version n to n + 1, inside the upgrade
 * transaction, and keeps what is there. A later shape is one more step on the
 * end, never an edit to one that has shipped.
 */
export type Step = (db: IDBDatabase, transaction: IDBTransaction) => void;

export const STEPS: Step[] = [
  (db) => {
    db.createObjectStore('lists', { keyPath: 'key' });
    db.createObjectStore('meta');
  },
];

/** The version of the database as this build shapes it. */
export const VERSION = STEPS.length;

/** What `meta` holds, by name. */
export type MetaValues = { owner: Owner; persist: PersistAnswer };

/** What one refresh changes, all in one transaction. */
export type Commit = {
  put: KeptList[];
  /** Lists Hatch answered `304` for: only these move. */
  touch: { list: KeptList['list']; answeredAt: number }[];
  remove: string[];
  /** Written only where the database has no owner yet. */
  owner?: Owner;
};

export type KeepDb = {
  readLists(): Promise<KeptList[]>;
  readList(key: string): Promise<KeptList | undefined>;
  readMeta<K extends keyof MetaValues>(name: K): Promise<MetaValues[K] | undefined>;
  writeMeta<K extends keyof MetaValues>(name: K, value: MetaValues[K]): Promise<void>;
  commit(changes: Commit): Promise<void>;
  close(): void;
};

/**
 * Opens Peck's database, taking it through every step it has not been through.
 * `onClose` says that the connection is gone - another tab is upgrading the
 * database - so the caller opens again rather than use a closed one.
 */
export function openKeepDb(factory: IDBFactory, steps: Step[] = STEPS, onClose?: () => void): Promise<KeepDb> {
  return new Promise((resolve, reject) => {
    const request = factory.open(DB_NAME, steps.length);

    request.onupgradeneeded = (event) => {
      const transaction = request.transaction!;
      try {
        for (let from = event.oldVersion; from < steps.length; from++) steps[from](request.result, transaction);
      } catch (error) {
        // An upgrade that cannot finish must not half-finish.
        transaction.abort();
        reject(error);
      }
    };
    request.onerror = () => reject(request.error ?? new Error('IndexedDB would not open'));
    request.onblocked = () => {};
    request.onsuccess = () => {
      const db = request.result;
      db.onversionchange = () => {
        db.close();
        onClose?.();
      };
      resolve(wrap(db));
    };
  });
}

function wrap(db: IDBDatabase): KeepDb {
  return {
    readLists: () => read(db, 'lists', (store) => store.getAll()).then((rows) => (rows as KeptList[]).sort(byKey)),
    readList: (key) => read(db, 'lists', (store) => store.get(key)) as Promise<KeptList | undefined>,
    readMeta: (name) => read(db, 'meta', (store) => store.get(name)) as Promise<never>,
    writeMeta: (name, value) => write(db, (_, meta) => void meta.put(value, name)),
    commit: (changes) => write(db, (lists, meta) => apply(changes, lists, meta)),
    close: () => db.close(),
  };
}

const byKey = (a: KeptList, b: KeptList) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0);

function apply(changes: Commit, lists: IDBObjectStore, meta: IDBObjectStore) {
  for (const row of changes.put) lists.put(row);

  for (const { list, answeredAt } of changes.touch) {
    const got = lists.get(list.key);
    got.onsuccess = () => {
      const row = got.result as KeptList | undefined;
      // A list another refresh took off the phone is not brought back by a 304.
      if (row) lists.put({ ...row, myRole: list.myRole, list, answeredAt });
    };
  }

  for (const key of changes.remove) lists.delete(key);

  if (changes.owner) {
    const got = meta.get('owner');
    got.onsuccess = () => {
      if (got.result === undefined) meta.put(changes.owner, 'owner');
    };
  }
}

function read(db: IDBDatabase, store: 'lists' | 'meta', ask: (store: IDBObjectStore) => IDBRequest): Promise<unknown> {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(store, 'readonly');
    const request = ask(transaction.objectStore(store));
    transaction.oncomplete = () => resolve(request.result);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB read was aborted'));
  });
}

/** One `readwrite` transaction over both stores: it all lands, or none of it does. */
function write(db: IDBDatabase, work: (lists: IDBObjectStore, meta: IDBObjectStore) => void): Promise<void> {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(['lists', 'meta'], 'readwrite');
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB write was aborted'));
    try {
      work(transaction.objectStore('lists'), transaction.objectStore('meta'));
    } catch (error) {
      transaction.abort();
      reject(error);
    }
  });
}
