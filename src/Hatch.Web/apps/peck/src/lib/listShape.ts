import type { ShownList, ShownTodo } from '../keep';

/** A list split at the person's own line, for the screen that draws it in rank order. */
export type ListShape = {
  /** Placed, open todos up to and including the line, in rank order. */
  before: ShownTodo[];
  /** Placed, open todos after the line, in rank order. */
  next: ShownTodo[];
  /** The open, placed todos above the line - `before.length`. */
  toGo: number;
  /** The list's todos done since local midnight, whoever ticked them. A dropped todo does not count. */
  doneToday: number;
};

/**
 * `full` split at `todayAfterKey`. Placed is open and not in the inbox. A line
 * key not among the placed todos - stale, or never set - counts the same as no
 * line: nothing is before it. `now` gives local midnight, so it moves with the
 * phone's own clock rather than Hatch's.
 */
export function shapeList(full: ShownList['full'], now: Date): ListShape {
  const placed = full.open.filter((todo) => !todo.inInbox);
  const at = full.todayAfterKey === null ? -1 : placed.findIndex((todo) => todo.key === full.todayAfterKey);

  const before = at < 0 ? [] : placed.slice(0, at + 1);
  const next = at < 0 ? placed : placed.slice(at + 1);

  const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();
  const doneToday = full.closed.filter((todo) => todo.state === 'done' && todo.closedAt !== null && Date.parse(todo.closedAt) >= midnight).length;

  return { before, next, toGo: before.length, doneToday };
}
