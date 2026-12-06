import { createApi } from './api';
import { waitingFor, type Aside, type ChangeInput, type QueuedChange, type Waiting } from './changes';
import { openKeepDb, STEPS, type Held, type KeepDb } from './db';
import { lay } from './overlay';
import { createPickTimer, type Decision } from './pickTimer';
import { prepare } from './prepare';
import { createRefresh } from './refresh';
import { discard, resend, resolveClash } from './resolveClash';
import { createSend, type Locks } from './send';
import { clearMarker as clearSessionMarker, readMarker, writeMarker, type Leaving, type Marker, type Session } from './signOut';
import type { Failure, KeptList, ShownList, Status } from './types';
import { newId } from './uuid';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { clearPeckDatabase } from '@hatch/ui/peckPhone';
import type { LingerTimers } from '../lib/linger';

export type KeepDeps = {
  fetch: typeof globalThis.fetch;
  indexedDB: IDBFactory;
  /** `localStorage`, scoped to the one key the signed-out marker lives at. */
  session: Session;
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
  /** `navigator.onLine`; defaults to always online where a test injects none. */
  onLine?: () => boolean;
  /** The clock of the five seconds to undo a choice; defaults to `globalThis` and is injected by a test. */
  timers?: LingerTimers;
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

  const isOnline = deps.onLine ?? (() => true);

  // A connection another tab closed is dropped, so the next read opens a fresh one.
  let opening: Promise<KeepDb> | null = null;
  // Once a marker is written, nothing here reads or writes the database again.
  const db = () => {
    if (readMarker(deps.session) !== 'none') return Promise.reject(new Error('Peck has signed out of Hatch on this phone'));
    return (opening ??= openKeepDb(deps.indexedDB, STEPS, () => (opening = null)).catch((error) => {
      opening = null;
      throw error;
    }));
  };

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

  /** What a choice becomes once its five seconds are up: a pick, queued and sent like any change. */
  function resolveNow(decision: Decision) {
    void (async () => {
      try {
        const wrote = await (
          await db()
        ).resolvePick((held) =>
          resolveClash(held, decision.asideId, decision.field, decision.keep, {
            id: (deps.newId ?? newId)(),
            madeAt: now().getTime(),
            list: '',
            kind: 'pick',
            change: decision.asideId,
            field: decision.field,
            keep: decision.keep,
          }),
        );
        notify();
        if (!wrote) return;
        void send.kick();
        otherWindows()?.postMessage('changed');
      } catch {
        // The phone's own storage failing is HA-3061's to tell; the question is still there to ask again.
      }
    })();
  }

  const timers: LingerTimers = deps.timers ?? {
    setTimeout: (run, ms) => globalThis.setTimeout(run, ms),
    clearTimeout: (handle) => globalThis.clearTimeout(handle as number),
  };
  const pickTimer = createPickTimer({ commit: resolveNow, timers });

  /** Resolves a set-aside row with `build`, then tells screens, here and in the other windows. */
  async function resolveAside(build: (held: Held) => ReturnType<typeof resend>, kick: boolean): Promise<void> {
    const wrote = await (await db()).resolvePick(build);
    notify();
    if (!wrote) return;
    if (kick) void send.kick();
    otherWindows()?.postMessage('changed');
  }

  const readChanges = async (): Promise<QueuedChange[]> => (await db()).readChanges();
  const readAside = async (): Promise<Aside[]> => (await (await db()).readHeld()).aside;

  /** What signing out now would leave behind, for the sheet to ask about before it does. */
  async function leaving(): Promise<Leaving> {
    const held = await (await db()).readHeld();
    return { waiting: held.changes.length, aside: held.aside.length, signal: isOnline() && status.failure !== 'no-signal' };
  }

  /**
   * Kicks the sender and waits for it to settle what it can - but not forever:
   * a sender that falls to retrying is left to it, since "send what you can
   * first" has already been answered by then.
   */
  async function sendFirst(): Promise<{ waiting: number; aside: number }> {
    const kicked = send.kick();
    let finished = false;
    void kicked.then(
      () => (finished = true),
      () => (finished = true),
    );
    await pollUntil(() => finished || send.state().state === 'waiting' || send.state().state === 'signed-out');
    const held = await (await db()).readHeld();
    return { waiting: held.changes.length, aside: held.aside.length };
  }

  // Shares one call to Hatch for every look, online and front that finds a marker owed.
  let owedCall: Promise<void> | null = null;

  /** Tells Hatch this device signed out, once, sharing the one call in flight with anybody else that asks. */
  function settleOwed(): Promise<void> {
    if (readMarker(deps.session) !== 'owed') return Promise.resolve();
    return (owedCall ??= api.signOut().then((read) => {
      if (read) {
        writeMarker(deps.session, 'done');
        notify();
      }
      owedCall = null;
    }));
  }

  /**
   * Clears the phone and signs out of Hatch. The clear runs whether Hatch can
   * be told or not, so a lost phone with no signal is still emptied; telling
   * Hatch is then `settleOwed`'s job, tried again on every look until it
   * answers.
   */
  async function signOut(): Promise<'signed-out' | 'owed'> {
    // The marker goes first: it shuts `db()` before anything already running
    // gets its turn, so nothing reopens the database while it is being cleared.
    writeMarker(deps.session, 'owed');
    notify();
    send.halt();
    if (opening) {
      try {
        (await opening).close();
      } catch {
        // Already failing to open; there is nothing open to close.
      }
      opening = null;
    }
    try {
      await clearPeckDatabase(deps.indexedDB);
    } catch {
      // Nothing more can be done about a database that will not delete.
    }
    otherWindows()?.postMessage('signed-out');

    const read = await api.signOut();
    if (read) {
      writeMarker(deps.session, 'done');
      notify();
      return 'signed-out';
    }
    return 'owed';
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

  /**
   * Looks now, and again when Peck comes back to the front, signal returns,
   * and every minute while in front. Each of those also kicks the sender
   * first, falling back to a plain refresh only where it did not go.
   *
   * With a marker present, none of that runs: the owed call is made instead,
   * where the marker is `owed`, and nothing else.
   */
  function start(page: KeepPage): () => void {
    otherWindows();
    const look = () => {
      if (readMarker(deps.session) !== 'none') {
        void settleOwed();
        return;
      }
      void send.kick().then((went) => {
        if (!went) void refresh();
      });
    };
    const online = () => {
      if (readMarker(deps.session) !== 'none') {
        void settleOwed();
        return;
      }
      void send.online().then((went) => {
        if (!went) void refresh();
      });
    };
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
    /** `none`, `owed` or `done`: whether this phone has signed out, and whether Hatch has been told. */
    marker: (): Marker => readMarker(deps.session),
    /** Clears the marker: this browser is signed in again, on this phone or another. */
    clearMarker: (): void => {
      clearSessionMarker(deps.session);
      notify();
    },
    /**
     * The person chose a side of one field of a clash. It is held for five
     * seconds, to be undone, and then queued as a `pick`.
     */
    decide: (asideId: string, field: Decision['field'], keepSide: Decision['keep']): void => pickTimer.decide({ asideId, field, keep: keepSide }),
    /** Takes back the choice still inside its five seconds. */
    undoDecision: (): void => pickTimer.cancel(),
    /** Lets a choice go uncommitted, as closing the sheet does: the question is asked again. */
    forgetDecision: (): void => pickTimer.cancel(),
    /** The choice inside its five seconds, or null; the snapshot of `useSyncExternalStore`. */
    decided: (): Decision | null => pickTimer.current(),
    subscribeDecision: (listener: () => void): (() => void) => pickTimer.subscribe(listener),
    /** Sends a refused change again, as it was made. */
    resendAside: (id: string): Promise<void> => resolveAside((held) => resend(held, id), true),
    /** Lets a refused change go. */
    discardAside: (id: string): Promise<void> => resolveAside((held) => discard(held, id), false),
    leaving,
    sendFirst,
    signOut,
    settleOwed,
    start,
  };
}

export type Keep = ReturnType<typeof createKeep>;

/** Checks `predicate` once a macrotask, so a real wait or a real fetch gets to run between checks. */
function pollUntil(predicate: () => boolean): Promise<void> {
  return new Promise((resolve) => {
    const check = () => {
      if (predicate()) {
        resolve();
        return;
      }
      setTimeout(check, 0);
    };
    check();
  });
}
