import type { Aside, QueuedChange } from './changes';
import type { Meeting } from './meeting';
import type { Owed, Stretch } from './stretch';
import type { HeldWorkSession, NoteDraft } from './workSession';
import type { KeptList, KeptProject, Owner, PersistAnswer } from './types';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { PECK_DB_NAME } from '@hatch/ui/peckPhone';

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
  // The queue of changes. The database numbers them, so their order holds across windows.
  (db) => {
    db.createObjectStore('changes', { keyPath: 'seq', autoIncrement: true });
  },
  // Changes Hatch held back or refused, kept beside the queue until the person chooses (HA-3060).
  (db) => {
    db.createObjectStore('aside', { keyPath: 'id' });
  },
];

/** The version of the database as this build shapes it. */
export const VERSION = STEPS.length;

/** What `meta` holds, by name. */
export type MetaValues = { owner: Owner; persist: PersistAnswer; lastList: string; stretch: Stretch; owed: Owed[]; meeting: Meeting; projects: KeptProject[]; clock: { on: boolean };
  /** The work session running now, as Hatch last said; null is not clocked in. Never queued: Hatch is the only one who ends it. */
  workSession: HeldWorkSession | null;
  /** The note typed and not saved, for the session it was typed in; null is none. Never queued, and gone with a sign-out. */
  noteDraft: NoteDraft | null;
};

/** What one refresh changes, all in one transaction. */
export type Commit = {
  put: KeptList[];
  /** Lists Hatch answered `304` for: only these move. */
  touch: { list: KeptList['list']; answeredAt: number }[];
  remove: string[];
  /** Written only where the database has no owner yet. */
  owner?: Owner;
  /** The projects Hatch just listed, replacing the last list. Left off where the read failed, so the last list stays. */
  projects?: KeptProject[];
  /**
   * Whether Hatch says the person keeps a clock. Written only where no `clock` change waits in the queue it
   * reads in the same transaction, since the phone's own value stands until Hatch has been told.
   */
  clock?: boolean;
  /** The work session Hatch says is running, or null for none. Left off where the read failed, so the copy stands. */
  workSession?: HeldWorkSession | null;
};

/** The copy and the queue as they stood at one moment. */
export type Held = {
  lists: KeptList[];
  /** In the order made. */
  changes: QueuedChange[];
  /** Set aside by a settle, in the order first queued. */
  aside: Aside[];
  owner: Owner | undefined;
};

/** A change before the database has numbered it. */
export type NewChange = QueuedChange extends infer C ? (C extends QueuedChange ? Omit<C, 'seq'> : never) : never;

/**
 * What one settle writes, all in one transaction: the changes a batch resolved
 * leave the queue by their `seq`; `aside` is put whole, new or rewritten;
 * `lists` are the stored rows a written change touched, whole, with their
 * `mark` cleared; `changes` are waiting ones rewritten in place, by `seq`.
 * `deleteAsideIds` are set-aside rows an answer has folded into a newer one.
 */
export type Plan = {
  deleteSeqs: number[];
  deleteAsideIds: string[];
  aside: Aside[];
  lists: KeptList[];
  changes: QueuedChange[];
};

/**
 * What answering a set-aside row does, all in one transaction: the row goes, or
 * is put back with some of its fields gone; `add` joins the end of the queue;
 * waiting changes go by `seq` or are rewritten in place.
 */
export type Resolution = {
  deleteAsideId?: string;
  putAside?: Aside;
  add?: NewChange;
  deleteSeqs?: number[];
  rewrite?: QueuedChange[];
};

/**
 * What one move of the stretch writes: the stretch it becomes, the change it
 * ends into, if any, and the owed list where it changes. An owed list left out
 * is left as it was; an empty one deletes the key.
 */
export type StretchMove = { stretch: Stretch | null; add?: NewChange | NewChange[]; owed?: Owed[]; clock?: boolean };

/** What one move of the meeting writes: the meeting it becomes (`null` ends it), and the change a line made in it queues, if any. */
export type MeetingMove = { meeting: Meeting | null; add?: NewChange };

export type KeepDb = {
  readLists(): Promise<KeptList[]>;
  readList(key: string): Promise<KeptList | undefined>;
  readMeta<K extends keyof MetaValues>(name: K): Promise<MetaValues[K] | undefined>;
  writeMeta<K extends keyof MetaValues>(name: K, value: MetaValues[K]): Promise<void>;
  commit(changes: Commit): Promise<void>;
  /** The waiting changes, in the order made. */
  readChanges(): Promise<QueuedChange[]>;
  readHeld(): Promise<Held>;
  /**
   * Puts one change on the end of the queue. `make` is given what is held in the
   * same transaction that writes, so nothing in this window or another can change
   * it in between. What `make` throws is thrown here, and nothing is written.
   */
  addChange(make: (held: Held) => NewChange): Promise<QueuedChange>;
  /**
   * Opens, moves or ends the one open stretch, and queues the change it ends
   * into, in one transaction. `build` is given what is held, the stretch held
   * now and the owed list held now, and answers what the stretch becomes
   * (`null` deletes it), any change to add, and the owed list where it
   * changes; `undefined` writes nothing. This answers what `build` answered,
   * so the caller can tell whether a change was queued. What `build` throws is
   * thrown here, and nothing is written.
   */
  changeStretch(build: (held: Held, stretch: Stretch | undefined, owed: Owed[], clock: boolean) => StretchMove | undefined): Promise<StretchMove | undefined>;
  /**
   * Starts, moves or ends the one running meeting, and queues the change a line
   * made in it comes to, in one transaction. `build` is given what is held and
   * the meeting held now, and answers what the meeting becomes (`null` deletes
   * it) and any change to add; `undefined` writes nothing. This answers what
   * `build` answered. What `build` throws is thrown here, and nothing is written.
   */
  changeMeeting(build: (held: Held, meeting: Meeting | undefined) => MeetingMove | undefined): Promise<MeetingMove | undefined>;
  /**
   * Settles a batch Hatch has answered. `build` is given what is held in the
   * same transaction that writes, so a change made while the batch was out is
   * seen and rewritten too. The plan it returns is written there, all or
   * nothing.
   */
  settle(build: (held: Held) => Plan): Promise<void>;
  /**
   * Answers a set-aside row. `build` is given what is held in the same
   * transaction that writes, and answers `undefined` where the row is gone,
   * another window having answered it: then nothing is written and this
   * answers false.
   */
  resolvePick(build: (held: Held) => Resolution | undefined): Promise<boolean>;
  close(): void;
};

/**
 * Opens Peck's database, taking it through every step it has not been through.
 * `onClose` says that the connection is gone - another tab is upgrading the
 * database - so the caller opens again rather than use a closed one.
 */
export function openKeepDb(factory: IDBFactory, steps: Step[] = STEPS, onClose?: () => void): Promise<KeepDb> {
  return new Promise((resolve, reject) => {
    const request = factory.open(PECK_DB_NAME, steps.length);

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
    writeMeta: (name, value) => write(db, ['meta'], (store) => void store('meta').put(value, name)),
    // A refresh replaces Hatch's answer and leaves what waits alone: the queue is only read, for the clock.
    commit: (changes) => write(db, ['lists', 'meta', 'changes'], (store) => apply(changes, store('lists'), store('meta'), store('changes'))),
    readChanges: () => read(db, 'changes', (store) => store.getAll()) as Promise<QueuedChange[]>,
    readHeld: () => readHeld(db),
    addChange: (make) => addChange(db, make),
    changeStretch: (build) => changeStretch(db, build),
    changeMeeting: (build) => changeMeeting(db, build),
    settle: (build) => settle(db, build),
    resolvePick: (build) => resolvePick(db, build),
    close: () => db.close(),
  };
}

const byKey = (a: KeptList, b: KeptList) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0);

function apply(changes: Commit, lists: IDBObjectStore, meta: IDBObjectStore, queue: IDBObjectStore) {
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

  if (changes.projects) meta.put(changes.projects, 'projects');

  if (changes.workSession !== undefined) meta.put(changes.workSession, 'workSession');

  if (changes.clock !== undefined) {
    const on = changes.clock;
    const waiting = queue.getAll();
    waiting.onsuccess = () => {
      if (!(waiting.result as QueuedChange[]).some((change) => change.kind === 'clock')) meta.put({ on }, 'clock');
    };
  }
}

type StoreName = 'lists' | 'meta' | 'changes' | 'aside';

const EVERY_STORE: StoreName[] = ['lists', 'meta', 'changes', 'aside'];

function read(db: IDBDatabase, store: StoreName, ask: (store: IDBObjectStore) => IDBRequest): Promise<unknown> {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(store, 'readonly');
    const request = ask(transaction.objectStore(store));
    transaction.oncomplete = () => resolve(request.result);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB read was aborted'));
  });
}

/** Asks for everything held; `then` runs inside the transaction, once all of it has answered. */
function gather(transaction: IDBTransaction, then: (held: Held) => void) {
  const lists = transaction.objectStore('lists').getAll();
  const changes = transaction.objectStore('changes').getAll();
  const aside = transaction.objectStore('aside').getAll();
  const owner = transaction.objectStore('meta').get('owner');
  // Requests answer in the order made, so when the last one does the others are done.
  owner.onsuccess = () =>
    then({
      lists: (lists.result as KeptList[]).sort(byKey),
      changes: changes.result as QueuedChange[],
      aside: (aside.result as Aside[]).sort(byAsideSeq),
      owner: owner.result as Owner | undefined,
    });
}

const byAsideSeq = (a: Aside, b: Aside) => a.seq - b.seq;

function readHeld(db: IDBDatabase): Promise<Held> {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(EVERY_STORE, 'readonly');
    let held: Held;
    gather(transaction, (found) => (held = found));
    transaction.oncomplete = () => resolve(held);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB read was aborted'));
  });
}

function addChange(db: IDBDatabase, make: (held: Held) => NewChange): Promise<QueuedChange> {
  return new Promise((resolve, reject) => {
    // `strict`: a change is on the phone's disk before anybody is told it is kept.
    const transaction = db.transaction(EVERY_STORE, 'readwrite', { durability: 'strict' });
    let added: QueuedChange;
    let refused: unknown;
    gather(transaction, (held) => {
      try {
        const change = make(held);
        const request = transaction.objectStore('changes').add(change);
        request.onsuccess = () => (added = { ...change, seq: request.result as number } as QueuedChange);
      } catch (error) {
        refused = error;
        transaction.abort();
      }
    });
    transaction.oncomplete = () => resolve(added);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(refused ?? transaction.error ?? new Error('IndexedDB write was aborted'));
  });
}

function changeStretch(db: IDBDatabase, build: (held: Held, stretch: Stretch | undefined, owed: Owed[], clock: boolean) => StretchMove | undefined): Promise<StretchMove | undefined> {
  return new Promise((resolve, reject) => {
    // `strict`: a stretch ended into the queue is on the phone's disk before anybody is told it is kept.
    const transaction = db.transaction(EVERY_STORE, 'readwrite', { durability: 'strict' });
    let answered: StretchMove | undefined;
    let refused: unknown;
    gather(transaction, (held) => {
      // Nested inside `gather`'s callback, which is legal while the transaction is live.
      const meta = transaction.objectStore('meta');
      const asked = meta.get('stretch');
      asked.onsuccess = () => {
        const askedOwed = meta.get('owed');
        askedOwed.onsuccess = () => {
          const askedClock = meta.get('clock');
          askedClock.onsuccess = () => {
            try {
              answered = build(
                held,
                asked.result as Stretch | undefined,
                (askedOwed.result as Owed[] | undefined) ?? [],
                (askedClock.result as { on: boolean } | undefined)?.on ?? true,
              );
              if (!answered) return;
              if (answered.stretch) meta.put(answered.stretch, 'stretch');
              else meta.delete('stretch');
              if (answered.clock !== undefined) meta.put({ on: answered.clock }, 'clock');
              const queue = transaction.objectStore('changes');
              for (const change of Array.isArray(answered.add) ? answered.add : answered.add ? [answered.add] : []) queue.add(change);
              if (answered.owed) {
                if (answered.owed.length === 0) meta.delete('owed');
                else meta.put(answered.owed, 'owed');
              }
            } catch (error) {
              answered = undefined;
              refused = error;
              transaction.abort();
            }
          };
        };
      };
    });
    transaction.oncomplete = () => resolve(answered);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(refused ?? transaction.error ?? new Error('IndexedDB write was aborted'));
  });
}

function changeMeeting(db: IDBDatabase, build: (held: Held, meeting: Meeting | undefined) => MeetingMove | undefined): Promise<MeetingMove | undefined> {
  return new Promise((resolve, reject) => {
    // `strict`: a line is on the phone's disk, with its note, before anybody is told it is kept.
    const transaction = db.transaction(EVERY_STORE, 'readwrite', { durability: 'strict' });
    let answered: MeetingMove | undefined;
    let refused: unknown;
    gather(transaction, (held) => {
      const asked = transaction.objectStore('meta').get('meeting');
      asked.onsuccess = () => {
        try {
          answered = build(held, asked.result as Meeting | undefined);
          if (!answered) return;
          const meta = transaction.objectStore('meta');
          if (answered.meeting) meta.put(answered.meeting, 'meeting');
          else meta.delete('meeting');
          if (answered.add) transaction.objectStore('changes').add(answered.add);
        } catch (error) {
          answered = undefined;
          refused = error;
          transaction.abort();
        }
      };
    });
    transaction.oncomplete = () => resolve(answered);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(refused ?? transaction.error ?? new Error('IndexedDB write was aborted'));
  });
}

function settle(db: IDBDatabase, build: (held: Held) => Plan): Promise<void> {
  return new Promise((resolve, reject) => {
    // `strict`: an answer is on the phone's disk before the change it settles can be sent again.
    const transaction = db.transaction(EVERY_STORE, 'readwrite', { durability: 'strict' });
    gather(transaction, (held) => {
      const plan = build(held);
      const changes = transaction.objectStore('changes');
      const aside = transaction.objectStore('aside');
      const lists = transaction.objectStore('lists');
      for (const seq of plan.deleteSeqs) changes.delete(seq);
      for (const id of plan.deleteAsideIds) aside.delete(id);
      for (const row of plan.aside) aside.put(row);
      for (const row of plan.lists) lists.put(row);
      for (const change of plan.changes) changes.put(change);
    });
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB write was aborted'));
  });
}

function resolvePick(db: IDBDatabase, build: (held: Held) => Resolution | undefined): Promise<boolean> {
  return new Promise((resolve, reject) => {
    // `strict`: a pick is on the phone's disk before the screen says it was kept.
    const transaction = db.transaction(EVERY_STORE, 'readwrite', { durability: 'strict' });
    let wrote = false;
    gather(transaction, (held) => {
      const resolution = build(held);
      if (!resolution) return;
      wrote = true;
      const changes = transaction.objectStore('changes');
      const aside = transaction.objectStore('aside');
      if (resolution.deleteAsideId !== undefined) aside.delete(resolution.deleteAsideId);
      if (resolution.putAside) aside.put(resolution.putAside);
      for (const seq of resolution.deleteSeqs ?? []) changes.delete(seq);
      for (const change of resolution.rewrite ?? []) changes.put(change);
      if (resolution.add) changes.add(resolution.add);
    });
    transaction.oncomplete = () => resolve(wrote);
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB write was aborted'));
  });
}

/** One `readwrite` transaction over the stores named: it all lands, or none of it does. */
function write(db: IDBDatabase, stores: StoreName[], work: (store: (name: StoreName) => IDBObjectStore) => void): Promise<void> {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(stores, 'readwrite');
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error ?? new Error('IndexedDB write was aborted'));
    try {
      work((name) => transaction.objectStore(name));
    } catch (error) {
      transaction.abort();
      reject(error);
    }
  });
}
