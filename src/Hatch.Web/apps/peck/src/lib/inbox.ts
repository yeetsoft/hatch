import type { ShownList, ShownTodo } from '../keep';
import { isMine } from './focusTodo';
import { landedOf } from './landed';
import { isWaiting } from './ticketLinks';

/**
 * The person's own inbox: open todos nobody has placed yet that are theirs or
 * nobody's. A todo somebody else was given leaves it for theirs, by this same
 * filter (HA-3027's decision). One waiting on Hatch - a ticket filing or not
 * yet landed - is out of it, and of its count.
 *
 * A todo that came back because its ticket landed or was shelved goes first,
 * the most recently landed first (HA-3069). The new asks follow, oldest first,
 * so one that lands during a walk sorts to the end on its own, being the newest.
 */
export function myInbox(full: ShownList['full'], ownerName?: string): ShownTodo[] {
  const mine = full.open.filter((todo) => todo.inInbox && !isWaiting(todo) && isMine(todo, ownerName));
  const landed = mine
    .flatMap((todo) => {
      const one = landedOf(todo);
      return one ? [{ todo, since: one.since }] : [];
    })
    .sort((a, b) => b.since - a.since)
    .map((one) => one.todo);
  const asks = mine.filter((todo) => !landed.includes(todo)).sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt));
  return [...landed, ...asks];
}

/** What the banner says of the inbox: how many in all, and of those how many came back because a ticket landed, and how many of them were shelved. */
export function inboxCounts(full: ShownList['full'], ownerName?: string): { count: number; landed: number; shelved: number } {
  const inbox = myInbox(full, ownerName);
  const marks = inbox.flatMap((todo) => landedOf(todo) ?? []);
  return { count: inbox.length, landed: marks.length, shelved: marks.filter((mark) => mark.kind === 'shelved').length };
}
