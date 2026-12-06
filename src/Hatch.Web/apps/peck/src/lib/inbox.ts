import type { ShownList, ShownTodo } from '../keep';
import { isMine } from './focusTodo';
import { isWaiting } from './ticketLinks';

/**
 * The person's own inbox: open todos nobody has placed yet that are theirs or
 * nobody's, oldest first. A todo somebody else was given leaves it for
 * theirs, by this same filter (HA-3027's decision). A todo that lands during
 * a walk sorts to the end on its own, since it is the newest. One waiting on
 * Hatch - a ticket filing or not yet landed - is out of it, and of its count.
 */
export function myInbox(full: ShownList['full'], ownerName?: string): ShownTodo[] {
  return full.open
    .filter((todo) => todo.inInbox && !isWaiting(todo) && isMine(todo, ownerName))
    .sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt));
}
