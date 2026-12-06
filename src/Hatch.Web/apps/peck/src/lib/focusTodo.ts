import type { ShownTodo } from '../keep';
import type { ListShape } from './listShape';
import { closedBy } from './tick';

/**
 * Whether the person has this todo or nobody does: unassigned, or given to
 * the list's owner by name. A todo somebody else was given is theirs to do.
 * The inbox and Focus draw this one line.
 */
export function isMine(todo: Pick<ShownTodo, 'assignee'>, ownerName?: string): boolean {
  return todo.assignee === null || todo.assignee.name === ownerName;
}

/**
 * The todo Focus opens on: the first above the person's line, in rank order,
 * that is theirs or nobody's. `shape.before` already leaves out a todo waiting
 * on a ticket, so none of those is chosen. Undefined where nothing qualifies.
 */
export function topTodo(shape: Pick<ListShape, 'before'>, ownerName?: string): ShownTodo | undefined {
  return shape.before.find((todo) => isMine(todo, ownerName));
}

/**
 * The todo Focus moves on to from `from`: the next open one above the line
 * that is the person's, in rank order after it, going round to the top. `order`
 * is the keys above the line as last seen while `from` was open, since a closed
 * todo has no rank in the copy; `before` is the line now, which says which of
 * them are still open and above it. A todo somebody else has, or that the
 * person passed over, is skipped, and so is `from` itself. A `from` not in
 * `order` - opened from below the line - starts at the top. Undefined where
 * nothing is left.
 */
export function nextTodo({
  order,
  before,
  from,
  ownerName,
  passed,
}: {
  order: readonly string[];
  before: readonly ShownTodo[];
  from: string;
  ownerName?: string;
  passed: ReadonlySet<string>;
}): ShownTodo | undefined {
  const at = order.indexOf(from);
  const candidates = at < 0 ? order : [...order.slice(at + 1), ...order.slice(0, at)];
  for (const key of candidates) {
    if (key === from || passed.has(key)) continue;
    const todo = before.find((one) => one.key === key);
    if (todo && isMine(todo, ownerName)) return todo;
  }
  // A todo that joined the line since `order` was read comes last, still in rank order.
  return before.find((todo) => !order.includes(todo.key) && todo.key !== from && !passed.has(todo.key) && isMine(todo, ownerName));
}

/**
 * Which one this is among today's: `n` counts the todos done today and the
 * ones above the line down to this one, `of` the todos done today and every
 * one above the line, somebody else's included. Null for a todo that is not
 * above the line.
 */
export function focusPosition(shape: Pick<ListShape, 'before' | 'doneToday'>, key: string): { n: number; of: number } | null {
  const at = shape.before.findIndex((todo) => todo.key === key);
  if (at < 0) return null;
  return { n: shape.doneToday + at + 1, of: shape.doneToday + shape.before.length };
}

/**
 * Why the todo on screen is closed, in a sentence: who closed it where that was
 * somebody else, `Closed on another device` where nobody else is named, and
 * nothing for a todo that is open or was closed here, which `closedWords`
 * already dates.
 */
export function closedSentence(todo: ShownTodo, ownerName: string | undefined): string | null {
  if (todo.state === 'open' || todo.closedHere) return null;
  const who = closedBy(todo, ownerName);
  if (!who) return 'Closed on another device.';
  return todo.state === 'done' ? `${who} marked this done.` : `${who} dropped this.`;
}
