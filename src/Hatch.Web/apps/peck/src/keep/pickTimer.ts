/**
 * The five seconds a person has to undo a side they have chosen. A choice is
 * held here and committed when they run out, not before: nothing is queued
 * until then, so Undo has nothing to take back. Shaped like `lib/linger.ts`.
 */

import type { ClashField } from './changes';
import type { LingerTimers } from '../lib/linger';

/** One side chosen: which set-aside row, which of its fields, and whose value to keep. */
export type Decision = { asideId: string; field: ClashField; keep: 'mine' | 'theirs' };

/** How long a choice can be undone. */
export const UNDO_MS = 5000;

export type PickTimer = {
  /** Holds a choice, and commits it after the time. A choice still held is let go uncommitted. */
  decide(decision: Decision): void;
  /** Lets the held choice go, uncommitted. */
  cancel(): void;
  /** The choice held now, or null. The same object until it changes, for `useSyncExternalStore`. */
  current(): Decision | null;
  subscribe(listener: () => void): () => void;
};

export function createPickTimer({ commit, timers, ms = UNDO_MS }: { commit: (decision: Decision) => void; timers: LingerTimers; ms?: number }): PickTimer {
  let held: Decision | null = null;
  let timer: unknown = null;
  const listeners = new Set<() => void>();

  const tell = () => {
    for (const listener of [...listeners]) listener();
  };

  function cancel() {
    if (timer !== null) timers.clearTimeout(timer);
    timer = null;
    if (held === null) return;
    held = null;
    tell();
  }

  return {
    decide(decision) {
      cancel();
      held = decision;
      timer = timers.setTimeout(() => {
        timer = null;
        held = null;
        tell();
        commit(decision);
      }, ms);
      tell();
    },
    cancel,
    current: () => held,
    subscribe(listener) {
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
  };
}
