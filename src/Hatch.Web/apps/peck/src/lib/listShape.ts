import type { ShownList, ShownTodo } from '../keep';
import { isWaiting } from './ticketLinks';
import { doneToday } from './tick';

/** A list split at the person's own line, for the screen that draws it in rank order. */
export type ListShape = {
  /** Placed, open todos up to and including the line, in rank order, less any waiting on Hatch. */
  before: ShownTodo[];
  /** Placed, open todos after the line, in rank order, less any waiting on Hatch. */
  next: ShownTodo[];
  /** Open todos that wait on a ticket not yet landed: out of the rank and the inbox, in a fold of their own. Placed ones in rank order, then those in the inbox, oldest first. */
  waiting: ShownTodo[];
  /** The open, placed todos above the line, not waiting - `before.length`. */
  toGo: number;
  /** The list's todos done since local midnight, whoever ticked them, newest first. A dropped todo is not among them. */
  done: ShownTodo[];
  /** `done.length`, for the masthead. */
  doneToday: number;
};

/**
 * `full` split at `todayAfterKey`. Placed is open and not in the inbox. The
 * split is made first, with every placed todo, and the waiting ones taken out
 * of both halves after, so a line under a todo now waiting still divides the
 * rest. A todo in the inbox that waits is in the fold
 * too, after the placed ones, oldest first. A line
 * key not among the placed todos - stale, or never set - counts the same as no
 * line: nothing is before it. `now` gives local midnight, so it moves with the
 * phone's own clock rather than Hatch's.
 */
export function shapeList(full: ShownList['full'], now: Date): ListShape {
  const placed = full.open.filter((todo) => !todo.inInbox);
  const at = full.todayAfterKey === null ? -1 : placed.findIndex((todo) => todo.key === full.todayAfterKey);

  const above = at < 0 ? [] : placed.slice(0, at + 1);
  const below = at < 0 ? placed : placed.slice(at + 1);
  const before = above.filter((todo) => !isWaiting(todo));
  const next = below.filter((todo) => !isWaiting(todo));
  const inbox = full.open
    .filter((todo) => todo.inInbox && isWaiting(todo))
    .sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt));
  const waiting = [...placed.filter(isWaiting), ...inbox];

  const done = doneToday(full, now);

  return { before, next, waiting, toGo: before.length, done, doneToday: done.length };
}
