import type { ShownList, ShownTodo } from '../keep';
import { returnedDraft } from './drafts';
import { isMine } from './focusTodo';
import { landedOf } from './landed';
import { isWaiting } from './ticketLinks';

/**
 * The person's own inbox: open todos nobody has placed yet that are theirs or
 * nobody's. A todo somebody else was given leaves it for theirs, by this same
 * filter (HA-3027's decision). One waiting on Hatch - a ticket filing or not
 * yet landed - is out of it, and of its count.
 *
 * A todo that came back goes first, the most recently returned first: one whose
 * ticket landed or was shelved (HA-3069), or one an agent handed back with a
 * draft. The new asks follow, oldest first, so one made during a walk sorts to
 * the end on its own, being the newest.
 */
export function myInbox(full: ShownList['full'], ownerName?: string): ShownTodo[] {
  const mine = full.open.filter((todo) => todo.inInbox && !isWaiting(todo) && isMine(todo, ownerName));
  const back = mine
    .flatMap((todo) => {
      // Both ways at once, the later of the two is when it last came back.
      const times = [landedOf(todo)?.since, returnedDraft(todo)?.since].filter((since) => since !== undefined);
      return times.length > 0 ? [{ todo, since: Math.max(...times) }] : [];
    })
    .sort((a, b) => b.since - a.since)
    .map((one) => one.todo);
  const asks = mine.filter((todo) => !back.includes(todo)).sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt));
  return [...back, ...asks];
}

/** What the banner says of the inbox: how many in all, and of those how many came back because a ticket landed, and how many of them were shelved. */
export function inboxCounts(full: ShownList['full'], ownerName?: string): { count: number; landed: number; shelved: number } {
  const inbox = myInbox(full, ownerName);
  const marks = inbox.flatMap((todo) => landedOf(todo) ?? []);
  return { count: inbox.length, landed: marks.length, shelved: marks.filter((mark) => mark.kind === 'shelved').length };
}
