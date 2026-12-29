/**
 * Sends the queue to Hatch, oldest first, a batch at a time, and settles what
 * it answers. One sender runs in the page; `kick()` is called when a change is
 * made, when Peck opens or comes to the front, and when signal returns.
 */

import { holdBusy } from '../lib/busy';
import type { Api } from './api';
import { todoOf, type ChangeResult, type QueuedChange } from './changes';
import type { KeepDb, Plan } from './db';
import type { KeepChannel } from './keep';
import { settle } from './settle';

/** The most changes one request carries; the route refuses more (`TodoChangesController.MaxChanges`). */
const BATCH_LIMIT = 500;
const INITIAL_WAIT_MS = 2_000;
const MAX_WAIT_MS = 5 * 60_000;
const LOCK_NAME = 'peck-send';
/** Asking again for a lock another page is still letting go of: six tries after the first, a third of a second apart. */
const LOCK_RETRIES = 6;
const LOCK_RETRY_MS = 350;
const COULD_NOT_READ = 'Hatch could not read this change';

export type Locks = Pick<LockManager, 'request'>;

export type SendState = {
  state: 'idle' | 'sending' | 'waiting' | 'signed-out';
  /** `gone` plus the queue at the last read: grows if more is made while this run is out. */
  waitingAtStart: number;
  /** How many changes this run has settled so far. */
  gone: number;
  /** By a todo's key, or, for one made here and not yet written, the id of the make. */
  todos: Record<string, 'sending' | 'sent' | 'set-aside'>;
  /** The key of each ticket this run has filed, in the order written. */
  filed: string[];
};

export type SendDeps = {
  api: Pick<Api, 'post'>;
  db: () => Promise<KeepDb>;
  now: () => Date;
  /** `navigator.locks`; absent where the browser has none, which sends from every window. */
  locks?: Locks | undefined;
  /** The line to Peck's other windows, opened when first wanted; posted to after each settle. */
  channel?: () => KeepChannel | undefined;
  /** Called each time this run moves, so this window hears it as the other windows do. */
  changed?: () => void;
  refresh: () => Promise<unknown>;
  /**
   * Asked each time a run holds the lock and is about to read the queue: false is no send. It says whether Hatch
   * is signed in as the person the phone belongs to, so nothing goes under another name.
   */
  guard?: () => Promise<boolean>;
  /** Defaults to `setTimeout`; injected so a test can skip the wait. */
  wait?: (ms: number, signal: AbortSignal) => Promise<void>;
};

const idleState: SendState = { state: 'idle', waitingAtStart: 0, gone: 0, todos: {}, filed: [] };

export function createSend(deps: SendDeps) {
  const wait = deps.wait ?? defaultWait;

  let state: SendState = idleState;
  let running: Promise<boolean> | null = null;
  let again = false;
  let waitAbort: AbortController | null = null;
  let lockAbort: AbortController | null = null;
  let halted = false;

  function broadcast() {
    deps.channel?.()?.postMessage('sent');
    deps.changed?.();
  }

  async function withLock(body: () => Promise<boolean>): Promise<boolean> {
    const locks = deps.locks;
    if (!locks) return body();

    // A page that has just been torn down may not have let go of the lock in the same tick, so a first answer of
    // "held" is asked again a few times before it is believed. A tab that is truly busy is left to finish and broadcast.
    for (let attempt = 0; attempt <= LOCK_RETRIES; attempt++) {
      if (halted) return false;
      let got = false;
      let result = false;
      await locks.request(LOCK_NAME, { ifAvailable: true }, async (lock) => {
        if (!lock) return;
        got = true;
        result = await body();
      });
      if (got) return result;
      if (attempt === LOCK_RETRIES) break;

      const controller = new AbortController();
      lockAbort = controller;
      try {
        await wait(LOCK_RETRY_MS, controller.signal);
      } catch {
        // Aborted by halt(): the loop's next turn sees it and stops.
      } finally {
        lockAbort = null;
      }
    }
    return false;
  }

  function markSending(batch: readonly QueuedChange[]) {
    const todos = { ...state.todos };
    for (const change of batch) {
      const key = todoOf(change);
      if (key) todos[key] = 'sending';
    }
    state = { ...state, todos };
  }

  function markSettled(batch: readonly QueuedChange[], results: readonly ChangeResult[]) {
    const byId = new Map(results.map((result) => [result.id.toLowerCase(), result]));
    const todos = { ...state.todos };
    const filed = [...state.filed];
    for (const change of batch) {
      const key = todoOf(change);
      if (!key) continue;
      const result = byId.get(change.id.toLowerCase());
      if (!result) break;

      if (result.outcome === 'refused' || result.outcome === 'clash') {
        todos[key] = 'set-aside';
      } else if (result.outcome === 'written' || result.outcome === 'already_written') {
        delete todos[key];
        todos[change.kind === 'make' && result.key ? result.key : key] = 'sent';
        if (change.kind === 'file' && result.key) filed.push(result.key);
      } else {
        break;
      }
    }
    state = { ...state, todos, filed };
  }

  type BatchOutcome = { kind: 'results'; results: ChangeResult[] } | { kind: 'unauthorized' } | { kind: 'failed' };

  async function sendBatch(batch: readonly QueuedChange[]): Promise<BatchOutcome> {
    const posted = await deps.api.post<{ results: ChangeResult[] }>('/api/todos/changes', { changes: batch.map(toWire) });

    if (posted.kind === 'unauthorized') return { kind: 'unauthorized' };
    if (posted.kind === 'failed') return { kind: 'failed' };
    if (posted.kind === 'ok') return { kind: 'results', results: posted.body?.results ?? [] };

    // `unreadable`: a batch of one is the refusal itself; a larger one is sent one at a time.
    if (batch.length === 1) return { kind: 'results', results: [{ id: batch[0].id, outcome: 'refused', reason: posted.sentence || COULD_NOT_READ }] };

    const results: ChangeResult[] = [];
    for (const change of batch) {
      // A halt may land between two resends: the rest are not posted.
      if (halted) return { kind: 'failed' };
      const sub = await sendBatch([change]);
      if (sub.kind !== 'results') return sub;
      results.push(...sub.results);
    }
    return { kind: 'results', results };
  }

  async function backoffWait(ms: number): Promise<void> {
    const controller = new AbortController();
    waitAbort = controller;
    state = { ...state, state: 'waiting' };
    broadcast();
    try {
      await wait(ms, controller.signal);
    } catch {
      // Aborted by online(): tried again at once, not after the rest of the wait.
    } finally {
      waitAbort = null;
      state = { ...state, state: 'sending' };
    }
  }

  async function run(): Promise<boolean> {
    if (halted) return false;
    const keepDb = await deps.db();
    state = { ...idleState, state: 'sending' };
    broadcast();

    let waitMs = INITIAL_WAIT_MS;
    let gone = 0;
    let sentAny = false;

    // A change made while the refresh is out only set `again`: round once more, or nobody would send it.
    drain: while (true) {
      while (true) {
        if (halted) {
          state = idleState;
          return false;
        }
        // Asked on every turn, not only the first: a sender that has been retrying must not carry on for somebody else.
        if (deps.guard && !(await deps.guard())) {
          state = idleState;
          return false;
        }
        if (halted) {
          state = idleState;
          return false;
        }
        again = false;
        const held = await keepDb.readHeld();
        // A halt may land while the queue is being read: what was read is not posted.
        if (halted) {
          state = idleState;
          return false;
        }
        state = { ...state, waitingAtStart: gone + held.changes.length, gone };

        if (held.changes.length === 0) {
          if (again) continue;
          break;
        }
        sentAny = true;

        const batch = held.changes.slice(0, BATCH_LIMIT);
        markSending(batch);
        broadcast();

        // Busy from the post to the settle that answers it, never across a wait: a new version may take over while this is idle.
        const release = holdBusy('send');
        let outcome: BatchOutcome;
        let plan: Plan | undefined;
        try {
          outcome = await sendBatch(batch);
          if (outcome.kind === 'results' && !halted) {
            const { results } = outcome;
            await keepDb.settle((fresh) => (plan = settle(fresh, batch, results, deps.now().getTime())));
          }
        } finally {
          release();
        }

        if (halted) {
          state = idleState;
          return false;
        }

        if (outcome.kind === 'unauthorized') {
          state = { ...state, state: 'signed-out' };
          broadcast();
          return false;
        }

        if (outcome.kind === 'failed') {
          await backoffWait(waitMs);
          waitMs = Math.min(waitMs * 2, MAX_WAIT_MS);
          continue;
        }

        // An answer came back: the wait resets, even where it then settles nothing and still has to wait.
        waitMs = INITIAL_WAIT_MS;
        gone += plan!.deleteSeqs.length;
        markSettled(batch, outcome.results);
        broadcast();

        if (plan!.deleteSeqs.length === 0) {
          await backoffWait(waitMs);
          waitMs = Math.min(waitMs * 2, MAX_WAIT_MS);
        }
      }

      if (!sentAny) {
        if (again && !halted) continue drain;
        state = { ...state, state: 'idle' };
        return false;
      }
      await deps.refresh();
      if (again && !halted) continue drain;
      state = { ...state, state: 'idle' };
      // `refresh` notifies while still sending, so the last idle is heard only from here.
      broadcast();
      return true;
    }
  }

  function kick(): Promise<boolean> {
    if (running) {
      again = true;
      return running;
    }
    running = withLock(run).finally(() => {
      running = null;
    });
    return running;
  }

  function online(): Promise<boolean> {
    if (waitAbort) {
      waitAbort.abort();
      return running!;
    }
    return kick();
  }

  /**
   * Stops this sender for good: no more posts, no more settles, and a
   * backoff wait in progress is cut short rather than run out. Signing out
   * calls this before it clears the database, so nothing here reaches for it
   * once that is gone.
   */
  function halt(): void {
    halted = true;
    waitAbort?.abort();
    lockAbort?.abort();
  }

  return { kick, online, halt, state: () => state };
}

export type Send = ReturnType<typeof createSend>;

function defaultWait(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(resolve, ms);
    signal.addEventListener('abort', () => {
      clearTimeout(timer);
      reject(new DOMException('The wait was aborted.', 'AbortError'));
    });
  });
}

/** `change` as the route takes it: no `seq`, `happenedAt` in place of `madeAt`, and `list` only for a `make` or a `today`. */
function toWire(change: QueuedChange): Record<string, unknown> {
  const wire: Record<string, unknown> = { ...change, happenedAt: new Date(change.madeAt).toISOString() };
  delete wire.seq;
  delete wire.madeAt;
  // For the screen only: the title and column a wait lays before Hatch has sent one.
  delete wire.shown;
  if (change.kind !== 'make' && change.kind !== 'today') delete wire.list;
  return wire;
}
