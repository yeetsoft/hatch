import { createApi } from './api';
import { openKeepDb, STEPS, type KeepDb } from './db';
import { createRefresh } from './refresh';
import type { Failure, KeptList, Status } from './types';

export type KeepDeps = {
  fetch: typeof globalThis.fetch;
  indexedDB: IDBFactory;
  /** `navigator.storage`; absent where the browser has none. */
  storage?: Pick<StorageManager, 'persist'> | undefined;
  now: () => Date;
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
 * The phone's copy of every list the person is in. Screens read it here and are
 * told when it changes; nothing else in Peck calls Hatch.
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

  let status: Status = { lastTried: null, failure: null };
  let version = 0;
  const listeners = new Set<() => void>();

  function notify() {
    version++;
    for (const listener of [...listeners]) listener();
  }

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

  /** Looks now, and again when Peck comes back to the front, signal returns, and every minute while in front. */
  function start(page: KeepPage): () => void {
    const look = () => void refresh();
    const seen = () => {
      if (page.document.visibilityState === 'visible') look();
    };

    look();
    page.document.addEventListener('visibilitychange', seen);
    page.addEventListener('online', look);
    const timer = setInterval(seen, REFRESH_EVERY_MS);

    return () => {
      clearInterval(timer);
      page.document.removeEventListener('visibilitychange', seen);
      page.removeEventListener('online', look);
    };
  }

  return {
    readLists: async (): Promise<KeptList[]> => (await db()).readLists(),
    readList: async (key: string): Promise<KeptList | undefined> => (await db()).readList(key),
    status: (): Status => status,
    refresh,
    /** Moves on every commit and every status change; the snapshot of `useSyncExternalStore`. */
    version: (): number => version,
    subscribe(listener: () => void): () => void {
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
    start,
  };
}

export type Keep = ReturnType<typeof createKeep>;
