import type { ChangeInput, ShownList, ShownTodo } from '../keep';

/** Ticking a todo off, and taking a tick back: what counts as done today, and the changes each of them is. */

type Full = ShownList['full'];

/** Local midnight on the phone's own clock, in ms since the epoch. */
export const midnightOf = (now: Date): number => new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime();

/**
 * The list's todos marked done since local midnight, newest first, whoever
 * ticked them. A dropped todo is not done, and one done at midnight itself
 * counts as today's.
 */
export function doneToday(full: Full, now: Date): ShownTodo[] {
  const midnight = midnightOf(now);
  return full.closed
    .filter((todo) => todo.state === 'done' && todo.closedAt !== null && Date.parse(todo.closedAt) >= midnight)
    .sort((a, b) => Date.parse(b.closedAt as string) - Date.parse(a.closedAt as string));
}

/** The placed, open todos in rank order: what a row is. */
const placedOpen = (full: Full): ShownTodo[] => full.open.filter((todo) => !todo.inInbox);

/** Whether the list has a line under a todo that is still placed and open. The same test `shapeList` makes. */
const hasLine = (full: Full): boolean => full.todayAfterKey !== null && placedOpen(full).some((todo) => todo.key === full.todayAfterKey);

export type Tick = {
  /** What the tick is. */
  done: ChangeInput;
  /** What puts the todo back exactly where it stood, to be made in order. */
  undo: ChangeInput[];
};

/** Closing the open todo `key` as `state`, and the changes that undo it: what `tickChanges` and `dropChanges` share. */
function closing(full: Full, key: string, state: 'done' | 'dropped'): Tick | null {
  const placed = placedOpen(full);
  const at = placed.findIndex((todo) => todo.key === key);
  const todo = full.open.find((one) => one.key === key);
  if (!todo) return null;

  const above = at > 0 ? placed[at - 1].key : undefined;
  const below = at >= 0 && at < placed.length - 1 ? placed[at + 1].key : undefined;

  const undo: ChangeInput[] = [
    { kind: 'state', todo: key, state: 'open', ...(above === undefined ? {} : { afterKey: above }), ...(below === undefined ? {} : { beforeKey: below }) },
  ];
  // Nothing placed beside it: back in the inbox it would not be a row. At the top of the rank it was one.
  if (at >= 0 && above === undefined && below === undefined) undo.push({ kind: 'place', todo: key, above: [], below: [] });
  if (full.todayAfterKey === key) undo.push({ kind: 'today', list: full.key, after: key });

  return { done: { kind: 'state', todo: key, state }, undo };
}

/**
 * The tick for the placed, open todo `key`, and the changes that undo it. The
 * neighbours and the line are read here, before the tick: closing a todo steps
 * a line under it up, and Undo puts the line back. Null for a todo that is not
 * open, or is not in the list.
 */
export const tickChanges = (full: Full, key: string): Tick | null => closing(full, key, 'done');

/** The same for dropping the open todo `key`: `done` is the drop, and `undo` puts it back where it stood, line and all. */
export const dropChanges = (full: Full, key: string): Tick | null => closing(full, key, 'dropped');

/**
 * The changes that take a tick or a drop back later, for the done or dropped
 * todo `key`: it is open again at the top of Before the line, since a todo
 * reopened is one that was not finished, so it is today's. Null for a todo
 * that is open, or not in the list.
 */
export function reopenChanges(full: Full, key: string): ChangeInput[] | null {
  const todo = full.closed.find((one) => one.key === key);
  if (!todo || todo.state === 'open') return null;

  const first = placedOpen(full)[0];
  const changes: ChangeInput[] = [{ kind: 'state', todo: key, state: 'open', ...(first ? { beforeKey: first.key } : {}) }];
  // With nothing placed, a reopened todo would go to the inbox: put it at the top of the rank.
  if (!first) changes.push({ kind: 'place', todo: key, above: [], below: [] });
  // With no line, nothing is before it yet: the line goes under this todo, so it is.
  if (!hasLine(full)) changes.push({ kind: 'today', list: full.key, after: key });
  return changes;
}

/**
 * Who ticked a done todo, where it was somebody other than the owner of this
 * phone: the actor of its newest status change. Nothing for a tick made here,
 * since an older done event is not it, or before the owner is known.
 */
export function closedBy(todo: ShownTodo, ownerName: string | undefined): string | undefined {
  if (todo.closedHere || ownerName === undefined) return undefined;

  let newest: ShownTodo['events'][number] | undefined;
  for (const event of todo.events) {
    if (event.kind !== 'status_changed') continue;
    if (!newest || Date.parse(event.at) > Date.parse(newest.at) || (event.at === newest.at && event.id > newest.id)) newest = event;
  }

  const actor = newest?.actor.trim();
  return actor && actor !== ownerName ? actor : undefined;
}
