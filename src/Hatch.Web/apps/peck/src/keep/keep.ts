import { createApi } from './api';
import { waitingFor, type Aside, type ChangeInput, type QueuedChange, type Waiting } from './changes';
import { openKeepDb, STEPS, type Held, type KeepDb } from './db';
import { lay } from './overlay';
import { prepare } from './prepare';
import { createRefresh } from './refresh';
import { createSend, type Locks } from './send';
import type { Failure, KeptList, ShownList, Status } from './types';
import { newId } from './uuid';

export type KeepDeps = {
  fetch: typeof globalThis.fetch;
  indexedDB: IDBFactory;
  /** `navigator.storage`; absent where the browser has none. */
  storage?: Pick<StorageManager, 'persist'> | undefined;
  now: () => Date;
  /** The id of a new change; a UUID. */
  newId?: () => string;
  /** Opens the line to Peck's other windows, when first wanted; answers nothing where the browser has none. */
  channel?: () => KeepChannel | undefined;
  /** `navigator.locks`; absent where the browser has none, which sends from every window. */
  locks?: Locks | undefined;
  /** The sender's wait between retries; defaults to `setTimeout` and is injected by a test. */
  wait?: (ms: number, signal: AbortSignal) => Promise<void>;
};

/** What `keep/` needs of a `BroadcastChannel`: what one window posts, every other one hears. */
export type KeepChannel = {
  postMessage(message: unknown): void;
  addEventListener(type: 'message', listener: () => void): void;
};

/** The parts of a page that say when to look again. `window` fits. */
export type KeepPage = {
  addEventListener: Window['addEventListener'];
  removeEventListener: Window['removeEventListener'];
  document: Pick<Document, 'visibilityState' | 'addEventListener' | 'removeEventListener'>;
};

/** How often Peck looks again while it is open and in front. */
export const REFRESH_EVERY_MS = 60_000;

/**
 * The phone's copy of every list the person is in, and the queue of changes
 * waiting to be sent. Screens read both here, make every change here, and are
 * told when either moves; nothing else in Peck calls Hatch or writes to the database.
 */
export function createKeep(deps: KeepDeps) {
  const { now } = deps;
  // The database and storage are read from `deps` when used, not when this is made.
  const api = createApi(deps.fetch);

  // A connection another tab closed is dropped, so the next read opens a fresh one.
  let opening: Promise<KeepDb> | null = null;
  const db = () =>
    (opening ??= openKeepDb(deps.indexedDB, STEPS, () => (opening = null)).catch((error) => {
      opening = null;
      throw error;
    }));

  const refreshOnce = createRefresh({ api, db, now });
  const send = createSend({ api, db, now, locks: deps.locks, channel: () => otherWindows(), changed: notify, refresh, wait: deps.wait });

  let status: Status = { lastTried: null, failure: null };
  let version = 0;
  const listeners = new Set<() => void>();

  function notify() {
    version++;
    for (const listener of [...listeners]) listener();
  }

  // Opened once, and not when this is made, so a test or a build step that imports it holds nothing open.
  let line: { channel: KeepChannel | undefined } | null = null;
  function otherWindows(): KeepChannel | undefined {
    if (!line) {
      line = { channel: deps.channel?.() };
      line.channel?.addEventListener('message', notify);
    }
    return line.channel;
  }

  const shown = (row: KeptList, held: Held): ShownList => ({ ...row, full: lay(row.full, held.changes, held.aside, held.owner) });

  async function shownLists(): Promise<ShownList[]> {
    const held = await (await db()).readHeld();
    return held.lists.map((row) => shown(row, held));
  }

  async function shownList(key: string): Promise<ShownList | undefined> {
    return (await shownLists()).find((list) => list.key === key);
  }

  /**
   * The one way Peck changes anything. The change is saved on the phone before
   * this answers, and what a screen reads shows it from then on. A change naming
   * a list or a todo the phone does not hold is refused, and nothing is saved.
   */
  async function change(input: ChangeInput): Promise<QueuedChange> {
    const added = await (await db()).addChange((held) => ({
      ...prepare(input, held.lists.map((row) => shown(row, held))),
      id: (deps.newId ?? newId)(),
      madeAt: now().getTime(),
    }));
    notify();
    void send.kick();
    otherWindows()?.postMessage('changed');
    return added;
  }

  const readChanges = async (): Promise<QueuedChange[]> => (await db()).readChanges();
  const readAside = async (): Promise<Aside[]> => (await (await db()).readHeld()).aside;

  /** Asks the browser once to keep Peck's storage, and remembers what it said. */
  async function askToPersist() {
    const storage = deps.storage;
    if (typeof storage?.persist !== 'function') return;
    try {
      const keep = await db();
      if ((await keep.readMeta('persist')) !== undefined) return;
      await keep.writeMeta('persist', { granted: await storage.persist(), at: now().getTime() });
    } catch {
      // Not being kept is no reason to fail a refresh that worked; the next one asks again.
    }
  }

  async function refresh(): Promise<Failure | null> {
    const outcome = await refreshOnce();
    status = { lastTried: now().getTime(), failure: outcome.kind === 'failed' ? outcome.reason : null };
    if (outcome.kind === 'committed') await askToPersist();
    notify();
    return status.failure;
  }

  /**
   * Looks now, and again when Peck comes back to the front, signal returns,
   * and every minute while in front. Each of those also kicks the sender
   * first, falling back to a plain refresh only where it did not go.
   */
  function start(page: KeepPage): () => void {
    otherWindows();
    const look = () =>
      void send.kick().then((went) => {
        if (!went) void refresh();
      });
    const online = () =>
      void send.online().then((went) => {
        if (!went) void refresh();
      });
    const seen = () => {
      if (page.document.visibilityState === 'visible') look();
    };

    look();
    page.document.addEventListener('visibilitychange', seen);
    page.addEventListener('online', online);
    const timer = setInterval(seen, REFRESH_EVERY_MS);

    return () => {
      clearInterval(timer);
      page.document.removeEventListener('visibilitychange', seen);
      page.removeEventListener('online', online);
    };
  }

  return {
    /** Hatch's last answer alone, with nothing that waits laid over it. A screen reads `shownLists`. */
    readLists: async (): Promise<KeptList[]> => (await db()).readLists(),
    /** Hatch's last answer for one list, alone. A screen reads `shownList`. */
    readList: async (key: string): Promise<KeptList | undefined> => (await db()).readList(key),
    /** Every list as a screen shows it. */
    shownLists,
    shownList,
    change,
    /** The changes waiting to be sent, in the order made. */
    readChanges,
    /** The changes Hatch held back or refused, for the person to choose over. */
    readAside,
    /** What waits for one todo, named by its key or, for one made here, its id. */
    waitingOn: async (todo: string): Promise<Waiting> => waitingFor(todo, await readChanges()),
    /** How many changes wait, in every list. */
    waitingCount: async (): Promise<number> => (await readChanges()).length,
    status: (): Status => status,
    refresh,
    /** What the sender is doing now: idle, sending, waiting to retry, or signed out; and each todo it is moving. */
    sendState: send.state,
    /** Moves on every commit, every status change and every change made, here or in another window; the snapshot of `useSyncExternalStore`. */
    version: (): number => version,
    subscribe(listener: () => void): () => void {
      otherWindows();
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
    start,
  };
}

export type Keep = ReturnType<typeof createKeep>;
