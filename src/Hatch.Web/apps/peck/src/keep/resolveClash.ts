/**
 * What answering a set-aside row does to what is held: pure, and given
 * everything it needs, so `db.ts` can run it inside the transaction that writes.
 * Each answers `undefined` where the row is gone - another window answered it
 * first - and then nothing is written.
 */

import { dropField, todoOf, withoutField, type ClashField } from './changes';
import type { Held, NewChange, Resolution } from './db';

/**
 * The person kept a side of one field of a clash. The row loses the field and
 * goes where none is left; `add` is the pick that says so. Keeping `theirs`
 * also drops what this person has queued for that field since: it was meant to
 * change a value they have now given up.
 */
export function resolveClash(held: Held, asideId: string, field: ClashField, keep: 'mine' | 'theirs', add: NewChange): Resolution | undefined {
  const row = held.aside.find((one) => one.id === asideId);
  if (!row) return undefined;

  const left = withoutField(row, field);
  const resolution: Resolution = left ? { putAside: left, add } : { deleteAsideId: row.id, add };

  const todo = todoOf(row.change);
  if (keep === 'theirs' && todo !== null) {
    const dropped = dropField(held.changes, todo, field);
    if (dropped.removedSeqs.length > 0) resolution.deleteSeqs = dropped.removedSeqs;
    if (dropped.changes.length > 0) resolution.rewrite = dropped.changes;
  }

  return resolution;
}

/** The person chose to send a refused change again: the row goes, and the change rejoins the queue as it was made. */
export function resend(held: Held, asideId: string): Resolution | undefined {
  const row = held.aside.find((one) => one.id === asideId);
  if (!row) return undefined;

  const { seq, ...change } = row.change;
  void seq;
  return { deleteAsideId: row.id, add: change as NewChange };
}

/** The person chose to let a refused change go. */
export function discard(held: Held, asideId: string): Resolution | undefined {
  const row = held.aside.find((one) => one.id === asideId);
  return row ? { deleteAsideId: row.id } : undefined;
}
