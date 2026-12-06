/**
 * The five seconds a person has to undo a hand-off. The hand-off shows at once,
 * and is queued when they run out, not before: nothing waits to be sent until
 * then, so Undo has nothing to take back. Shaped like `pickTimer.ts`.
 *
 * One hand-off is held at a time. Holding a second commits the first on the spot.
 */

import type { ChangeInput } from './changes';
import type { LingerTimers } from '../lib/linger';
import { UNDO_MS } from './pickTimer';

/** A hand-off as a caller makes it: what `keep.change` takes for one. */
export type HandoffInput = Extract<ChangeInput, { kind: 'handoff' }>;

export type HandoffHold = {
  /**
   * Holds a hand-off and starts the five seconds. Any hold already there is
   * committed first and this waits for it, so no frame lacks either.
   */
  hold(input: HandoffInput): Promise<void>;
  /** Drops a hand-off still inside its five seconds, sending nothing. False where nothing is held, or its commit has begun. */
  undo(): boolean;
  /** Commits the held hand-off now, and resolves once it has settled. Does nothing where none is held; joins a commit already running. */
  flush(): Promise<void>;
  /** The hand-off held now, from the moment it is held until its commit has settled, or null. The same object until it changes. */
  current(): HandoffInput | null;
  subscribe(listener: () => void): () => void;
};

export function createHandoffHold({
  commit,
  timers,
  ms = UNDO_MS,
}: {
  commit: (input: HandoffInput) => Promise<unknown>;
  timers: LingerTimers;
  ms?: number;
}): HandoffHold {
  let held: HandoffInput | null = null;
  let timer: unknown = null;
  let committing: Promise<void> | null = null;
  // The hand-off waiting behind a commit: it takes the place of the one committed in the same step, so no look finds nothing held.
  let successor: HandoffInput | null = null;
  // Every `hold` waits its turn on this one chain.
  let chain: Promise<void> = Promise.resolve();
  const listeners = new Set<() => void>();

  const tell = () => {
    for (const listener of [...listeners]) listener();
  };

  function stopTimer() {
    if (timer !== null) timers.clearTimeout(timer);
    timer = null;
  }

  function commitNow(): Promise<void> {
    if (committing) return committing;
    if (held === null) return Promise.resolve();
    stopTimer();
    const input = held;
    committing = (async () => {
      // Past the line that sets `committing`, so a commit that throws at once cannot leave it set.
      await Promise.resolve();
      try {
        await commit(input);
      } catch {
        // The phone's own storage failing is HA-3061's to tell; the hand-off is let go.
      } finally {
        held = successor;
        successor = null;
        committing = null;
        tell();
      }
    })();
    return committing;
  }

  return {
    hold(input) {
      const run = chain.then(async () => {
        if (held !== null || committing) {
          successor = input;
          await commitNow();
        } else {
          held = input;
        }
        // Undone in the moment between, it is no longer held and there is nothing to time.
        if (held !== input) return;
        timer = timers.setTimeout(() => {
          timer = null;
          void commitNow();
        }, ms);
        tell();
      });
      chain = run.catch(() => undefined);
      return run;
    },
    undo() {
      if (committing || held === null) return false;
      stopTimer();
      held = null;
      tell();
      return true;
    },
    flush: commitNow,
    current: () => held,
    subscribe(listener) {
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
  };
}
