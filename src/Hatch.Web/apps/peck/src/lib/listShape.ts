import type { ShownList, ShownTodo } from '../keep';
import { ownAgentHas } from './agentOf';
import { isWaiting } from './ticketLinks';
import { doneToday } from './tick';

/** A list split at the person's own line, for the screen that draws it in rank order. */
export type ListShape = {
  /** Placed, open todos up to and including the line, in rank order, less any waiting on Hatch or with the reader's agent. */
  before: ShownTodo[];
  /** Placed, open todos after the line, in rank order, less any waiting on Hatch or with the reader's agent. */
  next: ShownTodo[];
  /** Open todos that wait on a ticket not yet landed: out of the rank and the inbox, in a fold of their own. Placed ones in rank order, then those in the inbox, oldest first. */
  waiting: ShownTodo[];
  /** Open todos the reader's own agent has: out of the rank, the inbox and the count, in a fold of their own. Placed ones in rank order, then those in the inbox, oldest first. Empty until the reader is known. */
  agent: ShownTodo[];
  /** The open, placed todos above the line, not waiting and not with the reader's agent - `before.length`. */
  toGo: number;
  /** The list's todos done since local midnight, whoever ticked them, newest first. A dropped todo is not among them. */
  done: ShownTodo[];
  /** `done.length`, for the masthead. */
  doneToday: number;
};

/**
 * `full` split at `todayAfterKey`. Placed is open and not in the inbox. The
 * split is made first, with every placed todo, and the waiting ones and the
 * ones with the reader's agent taken out of both halves after, so a line under
 * a todo now out of the rows still divides the rest. A todo in the inbox that
 * waits, or that the agent has, is in its fold too, after the placed ones,
 * oldest first. A todo that does both is in the agent's fold alone: one place.
 * A line key not among the placed todos - stale, or never set - counts the
 * same as no line: nothing is before it. `now` gives local midnight, so it
 * moves with the phone's own clock rather than Hatch's. `ownerName` is the
 * reader; with none given nothing counts as their agent's, which is how the
 * list reads before the phone has said who the owner is.
 */
export function shapeList(full: ShownList['full'], now: Date, ownerName?: string): ListShape {
  const withAgent = (todo: ShownTodo): boolean => ownAgentHas(todo, full.members, ownerName);
  const waitsHere = (todo: ShownTodo): boolean => isWaiting(todo) && !withAgent(todo);
  const out = (todo: ShownTodo): boolean => isWaiting(todo) || withAgent(todo);
  const oldestFirst = (a: ShownTodo, b: ShownTodo) => Date.parse(a.createdAt) - Date.parse(b.createdAt);

  const placed = full.open.filter((todo) => !todo.inInbox);
  const at = full.todayAfterKey === null ? -1 : placed.findIndex((todo) => todo.key === full.todayAfterKey);

  const above = at < 0 ? [] : placed.slice(0, at + 1);
  const below = at < 0 ? placed : placed.slice(at + 1);
  const before = above.filter((todo) => !out(todo));
  const next = below.filter((todo) => !out(todo));
  const inInbox = full.open.filter((todo) => todo.inInbox);
  const waiting = [...placed.filter(waitsHere), ...inInbox.filter(waitsHere).sort(oldestFirst)];
  const agent = [...placed.filter(withAgent), ...inInbox.filter(withAgent).sort(oldestFirst)];

  const done = doneToday(full, now);

  return { before, next, waiting, agent, toGo: before.length, done, doneToday: done.length };
}
