/**
 * Where Peck stands with Hatch, for the strip under the masthead: no signal,
 * sending what waited, something that needs the person, or nothing to say. It
 * is read from `keep` and the browser, never from a screen, and it is a store
 * a screen subscribes to with `useSyncExternalStore`.
 *
 * The order is fixed: no signal over signed out over sending over needs you
 * over nothing. A phone holding another person's lists says nothing here: the
 * page itself asks what to do with them.
 */
import type { Aside, QueuedChange } from '../keep/changes';
import type { SendState } from '../keep/send';
import type { Status } from '../keep/types';

export type Standing =
  | { kind: 'clear' }
  /** `saved` is how many changes wait on this phone. */
  | { kind: 'no-signal'; saved: number }
  /** Hatch's sign-in ran out and signal is back: `waiting` changes stay on the phone until the person signs in. */
  | { kind: 'signed-out'; waiting: number }
  /** `sent` of `of` changes this run has settled. */
  | { kind: 'sending'; sent: number; of: number }
  /** `aside` changes are held for the person; `sent` of `of` is this window's last run that sent, or 0 of 0 where it has sent none. */
  | { kind: 'needs-you'; aside: number; sent: number; of: number };

/** How long the sender must be out, without a break, before the strip says so. */
export const SENDING_AFTER_MS = 1000;

export const CLEAR: Standing = { kind: 'clear' };

/** What `standing` reads of `keep`. */
export type StandingKeep = {
  readChanges(): Promise<QueuedChange[]>;
  readAside(): Promise<Aside[]>;
  sendState(): SendState;
  status(): Status;
  /** Hatch refused a call and has not named anybody since. */
  signedOut(): boolean;
  /** The phone holds another person's lists. */
  stranger(): unknown;
  subscribe(listener: () => void): () => void;
};

/** The parts of a page that say whether there is signal. `window` fits. */
export type StandingPage = {
  navigator: { onLine: boolean };
  addEventListener(type: 'online' | 'offline', listener: () => void): void;
  removeEventListener(type: 'online' | 'offline', listener: () => void): void;
};

export type StandingTimers = {
  setTimeout(run: () => void, ms: number): unknown;
  clearTimeout(handle: unknown): void;
  now(): number;
};

export type StandingStore = {
  get(): Standing;
  subscribe(listener: () => void): () => void;
};

export function createStanding({ keep, page, timers }: { keep: StandingKeep; page: StandingPage; timers: StandingTimers }): StandingStore {
  let snapshot: Standing = CLEAR;
  const listeners = new Set<() => void>();

  // Set while a subscriber is listening.
  let stop: (() => void) | null = null;
  let reading = 0;
  let timer: unknown = null;
  /** When the sender was first seen sending, with no break since. */
  let sendingSince: number | null = null;
  /** The last run this window saw send anything, kept because the next run zeroes the sender's counters. */
  let lastRun: { sent: number; of: number } | null = null;

  function replace(next: Standing) {
    if (JSON.stringify(next) === JSON.stringify(snapshot)) return;
    snapshot = next;
    for (const listener of [...listeners]) listener();
  }

  function schedule(ms: number | null) {
    if (timer !== null) timers.clearTimeout(timer);
    timer = ms === null ? null : timers.setTimeout(() => ((timer = null), void look()), ms);
  }

  async function look() {
    const mine = ++reading;
    let saved: number;
    let aside: number;
    try {
      [saved, aside] = await Promise.all([keep.readChanges().then((changes) => changes.length), keep.readAside().then((held) => held.length)]);
    } catch {
      // The phone's own storage failing is HA-3061's to tell; the strip says nothing of it.
      if (mine === reading) replace(CLEAR);
      return;
    }
    // A later look has started: it will answer, and this one is stale.
    if (mine !== reading) return;

    if (keep.stranger()) {
      replace(CLEAR);
      return;
    }

    const send = keep.sendState();
    const offline = page.navigator.onLine === false;
    // A run that finds nothing is not sending: one starts on every look.
    const out = send.state === 'sending' && send.waitingAtStart > 0;

    const at = timers.now();
    if (!out) sendingSince = null;
    else sendingSince ??= at;

    if (send.gone > 0) lastRun = { sent: send.gone, of: send.waitingAtStart };
    if (aside === 0) lastRun = null;

    const failed = keep.status().failure === 'no-signal';
    const noSignal = offline || send.state === 'waiting' || (failed && !out);

    const waited = sendingSince === null ? 0 : at - sendingSince;
    const showSending = out && waited >= SENDING_AFTER_MS;
    schedule(out && !showSending ? SENDING_AFTER_MS - waited : null);

    if (noSignal) replace({ kind: 'no-signal', saved });
    else if (keep.signedOut()) replace({ kind: 'signed-out', waiting: saved });
    else if (showSending) replace({ kind: 'sending', sent: send.gone, of: send.waitingAtStart });
    else if (aside > 0) replace({ kind: 'needs-you', aside, sent: lastRun?.sent ?? 0, of: lastRun?.of ?? 0 });
    else replace(CLEAR);
  }

  const again = () => void look();

  function start() {
    const unsubscribe = keep.subscribe(again);
    page.addEventListener('online', again);
    page.addEventListener('offline', again);
    stop = () => {
      unsubscribe();
      page.removeEventListener('online', again);
      page.removeEventListener('offline', again);
      schedule(null);
      // Anything still being read is dropped.
      reading++;
      sendingSince = null;
    };
    void look();
  }

  return {
    get: () => snapshot,
    subscribe(listener) {
      listeners.add(listener);
      if (listeners.size === 1) start();
      return () => {
        listeners.delete(listener);
        if (listeners.size === 0) {
          stop?.();
          stop = null;
        }
      };
    },
  };
}
