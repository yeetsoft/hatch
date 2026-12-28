import type { ChangeBasis } from '../types';

/* The rules of looking at a page that says what changed, Ambitions and
   Readiness: which instant a read asks from, and when the visit is recorded.
   Plain functions, so they are tested without a DOM; the pages only wire them
   to a ref and an effect. */

/** What a read says of the instant it ran from. */
export type Looked = { since: string; basis: ChangeBasis };

/** What the first drawn read of this mount ran from, kept so every later read
    asks from the same instant, whatever visit has been recorded since. */
export type HeldVisit = Looked;

/** The `since` to send: none before a read has been held, which leaves the
    server to find it. */
export const sinceToSend = (held: HeldVisit | null): string | undefined => held?.since;

/**
 * Whether to record the visit now. Only for a draw made for the scope in force,
 * only where what changed was read (a failed read is not a look), and only once
 * in a mount.
 */
export function shouldRecord({
  current,
  changes,
  recorded,
}: {
  current: boolean;
  changes: Looked | null;
  recorded: boolean;
}): boolean {
  return current && changes !== null && !recorded;
}

/** What to keep after a draw: the first read's instant and basis, never a later one's. */
export function holdFirstRead(held: HeldVisit | null, changes: Looked): HeldVisit {
  return held ?? { since: changes.since, basis: changes.basis };
}

/** The basis to draw. A later read sends the held `since` and so comes back
    `given`; the held basis is shown instead, so a first-visit note survives. */
export function shownBasis(held: HeldVisit | null, changes: Looked): ChangeBasis {
  return held?.basis ?? changes.basis;
}
