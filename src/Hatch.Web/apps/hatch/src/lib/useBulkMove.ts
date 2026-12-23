/* What happens around the confirmation a bulk move of children raises. The shape
   of useMoveConfirmation, with two differences: what it asks about is a set of
   keys and a column, and what comes back is a result the page shows afterwards.

   Leave them sends nothing and keeps the ticks. A request refused whole - a 400,
   a lost connection - stays in the dialog as a sentence, and the ticks stay. */

import { useCallback, useState } from 'react';
import { message } from './errors';
import { moveTicked } from './childBulk';
import type { IssueBulkResult } from '../types';

export interface BulkMove {
  /** The move being asked about, or null when nothing is. */
  asking: { keys: string[]; statusId: number } | null;
  /** The request is out: the confirm stops taking presses and says so. */
  busy: boolean;
  /** What the request was refused with, as a sentence. Null while nothing has. */
  error: string | null;
  /** What the last move did, until it is cleared. */
  outcome: IssueBulkResult | null;
  ask: (keys: string[], statusId: number) => void;
  confirm: () => void;
  close: () => void;
  /** Forget the last outcome. */
  clearOutcome: () => void;
}

/** `reload` reads the page again once the request has answered; `onMoved` runs
    after it, which is where the ticks clear. */
export function useBulkMove(reload: () => Promise<void> | void, onMoved: () => void): BulkMove {
  const [asking, setAsking] = useState<{ keys: string[]; statusId: number } | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [outcome, setOutcome] = useState<IssueBulkResult | null>(null);

  const ask = useCallback((keys: string[], statusId: number) => {
    setAsking({ keys, statusId });
    setBusy(false);
    setError(null);
  }, []);

  const close = useCallback(() => {
    setAsking(null);
    setBusy(false);
    setError(null);
  }, []);

  const clearOutcome = useCallback(() => setOutcome(null), []);

  const confirm = useCallback(() => {
    if (!asking || busy) return;

    setBusy(true);
    setError(null);

    void (async () => {
      try {
        const result = await moveTicked(asking.keys, asking.statusId, reload);
        setOutcome(result);
        setAsking(null);
        setBusy(false);
        onMoved();
      } catch (err) {
        setError(message(err));
        setBusy(false);
      }
    })();
  }, [asking, busy, reload, onMoved]);

  return { asking, busy, error, outcome, ask, confirm, close, clearOutcome };
}
