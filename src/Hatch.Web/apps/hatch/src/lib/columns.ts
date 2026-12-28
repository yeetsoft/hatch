/* Which columns are the board, and what counts as work that has stopped.

   Two one-line questions, in a module of their own for the reason lib/place.ts
   and lib/closeSubtree.ts are: they are asked on four screens, and four copies
   of `!s.isDeferred` is four places to forget it. The server holds the same two
   answers in Columns.cs and reads them the same way - a board measured off the
   columns it actually draws, and a ticket that has stopped counting as stopped
   however it got there.

   Nothing here is a transition rule. Every column is still a legal destination
   for every issue (docs/hatch.md, "Non-goals"); this only says which of them
   the board is made of. */

import type { FlowRole } from '@hatch/ui';
import type { Status } from '../types';
import type { TileFill } from '../components/TypeGlyph';

/**
 * The columns the board draws, in the order it draws them.
 *
 * A deferred column is left out because a column on the board is a drop target,
 * and a siding is exactly the place work must not drift into by being dragged
 * one column too far. The way into one is the issue page's status bar, which is
 * a press somebody has to mean.
 *
 * The API sends every column on every read regardless - the issue page needs
 * the deferred ones in order to offer them - so this is the only thing standing
 * between the two, and every board-shaped list goes through it.
 */
export const boardColumns = (statuses: Status[]): Status[] => statuses.filter((s) => !s.isDeferred);

/**
 * Which drawn columns take a flow icon on a winter holiday, by the column's id:
 * `delivered` on each terminal column, `inFlight` on the implementation column,
 * and `waiting` on the drawn column just left of it, where there is one and it
 * is not itself terminal.
 *
 * Measured, never named - an operator renames columns. A deferred column is not
 * drawn, so it is stepped over. With no implementation column only the delivered
 * icons show, and a terminal column keeps `delivered` even where it also stands
 * just left of the implementation column.
 */
export function flowRoles(statuses: Status[]): Map<number, FlowRole> {
  const board = boardColumns(statuses);
  const roles = new Map<number, FlowRole>();
  const impl = implementation(statuses);
  const at = impl ? board.findIndex((s) => s.id === impl.id) : -1;

  if (impl && at >= 0) {
    roles.set(impl.id, 'inFlight');
    const before = board[at - 1];
    if (before && !before.isTerminal) roles.set(before.id, 'waiting');
  }
  for (const s of board) if (s.isTerminal) roles.set(s.id, 'delivered');
  return roles;
}

/**
 * The drawn columns that show no card: the ids of the columns none of `shown`
 * sits in. `shown` is the filter's output, so a column whose cards the filter
 * holds back counts as showing none, exactly like a column with no cards at
 * all. It is measured before a column's own "+ N waiting" fold, so a column
 * whose only cards are folded keeps its width - the fold button is work.
 */
export function narrowColumns(columns: Status[], shown: readonly { statusId: number }[]): Set<number> {
  const occupied = new Set(shown.map((c) => c.statusId));
  return new Set(columns.filter((c) => !occupied.has(c.id)).map((c) => c.id));
}

/**
 * The board grid's `grid-template-columns`, one track per drawn column in board
 * order. The two tracks are custom properties on `.hatch-board` (App.css), so
 * the 2:1 ratio between a narrow and a full column is stated once, in CSS.
 */
export function columnTracks(columns: Status[], narrow: ReadonlySet<number>): string {
  return columns.map((c) => (narrow.has(c.id) ? 'var(--column-track-narrow)' : 'var(--column-track)')).join(' ');
}

/**
 * Whether work sitting in this column has stopped: shipped, or shelved.
 *
 * The two are not the same fact and are stored apart - a rollup counts one and
 * discards the other - but wherever the question is "is anybody still expecting
 * this to move", they answer it together. A due date on a parked ticket is not
 * a date anybody is late for, and a parked child is not open work to be swept
 * into its parent's column.
 */
export const isSettled = (status: Status | undefined): boolean =>
  status ? status.isTerminal || status.isDeferred : false;

/**
 * Whether a question on this issue has stopped being something a person
 * owes an answer to: true once the issue has shipped, in a terminal
 * column, or been deferred. An operator who parks a ticket is asked nothing
 * more about it, and the board's reads agree (Questions.Waiting).
 *
 * The same as isSettled, kept as its own name so a reader of a question card
 * sees which question is being asked. A deferred card is told apart from a
 * shipped one by the status's own flags, not by this.
 */
export const isObviated = (status: Status | undefined): boolean => isSettled(status);

/** The board's columns, and the shelf beside them - the two-part list every
    status bar and status picker draws: the lanes in board order, then the
    deferred columns set apart. */
export function statusChoices(statuses: Status[]): { lanes: Status[]; shelf: Status[] } {
  return { lanes: boardColumns(statuses), shelf: statuses.filter((s) => s.isDeferred) };
}

/**
 * The column immediately to the right, or null at the end of the board.
 *
 * Deferred and terminal columns have nothing after them: work is never
 * advanced into a siding, and a shipped or shelved column is where a board
 * walk stops.
 */
function advance(statuses: Status[], from: Status): Status | null {
  if (from.isTerminal || from.isDeferred) return null;
  const board = boardColumns(statuses);
  const at = board.findIndex((s) => s.id === from.id);
  return at >= 0 && at + 1 < board.length ? board[at + 1] : null;
}

/**
 * The last stop before shipped: the column immediately left of the first
 * terminal one, or the rightmost column on a board with no terminal column
 * at all - stepping back further over any protected columns standing in
 * that run, since a protected column is one a person gated, not one work
 * drifts into on its way to review.
 *
 * Measured rather than named, mirroring the server's Columns.AwaitingReview -
 * an operator renames columns, and a hardcoded "review" would be a rule that
 * quietly stopped applying.
 */
export function awaitingReview(statuses: Status[]): Status | null {
  const board = boardColumns(statuses);
  const terminal = board.findIndex((s) => s.isTerminal);
  let at = terminal < 0 ? board.length - 1 : terminal - 1;
  while (at >= 0 && board[at].isProtected) at--;
  return at >= 0 ? board[at] : null;
}

/**
 * The column where code gets written: the one a person ticked
 * isImplementation on. Where none is ticked, the one whose own next move is
 * into the awaiting-review column. Null only on an unticked board too short
 * to have one.
 *
 * Mirrors the server's Columns.Implementation for the same reason
 * awaitingReview does - a tick on a deferred or terminal column is ignored,
 * since the board then answers as if nothing were ticked.
 */
export function implementation(statuses: Status[]): Status | null {
  const ticked = statuses.find((s) => s.isImplementation && !s.isDeferred && !s.isTerminal);
  if (ticked) return ticked;
  const review = awaitingReview(statuses);
  return review ? (statuses.find((s) => advance(statuses, s)?.id === review.id) ?? null) : null;
}

/**
 * The column a dispatch out of `from` ends in: the next one, except for the
 * awaiting-review column, which is dispatched to itself - only a person
 * decides that something shipped, so there is nowhere to advance it to - and
 * except where the next column is terminal or protected, which a dispatch is
 * not allowed to land work in.
 *
 * Mirrors the server's Columns.Target. Stays unexported, same as advance():
 * nothing outside this file dispatches, so nothing outside it needs the
 * self-dispatch rule.
 */
function target(statuses: Status[], from: Status): Status | null {
  const next = advance(statuses, from);
  if (next && (next.isTerminal || next.isProtected) && awaitingReview(statuses)?.id === from.id) {
    return from;
  }
  return next;
}

/**
 * Whether a status is the implementation column or one to its right on the
 * board, a terminal column included - where work has begun. False for a status
 * that is unknown or deferred, and on a board with no implementation column.
 *
 * Measured in board order, as tileFill measures its outline: the same line
 * between work not yet begun and work that has.
 */
export function fromImplementation(statuses: Status[], statusId: number): boolean {
  const status = statuses.find((s) => s.id === statusId);
  const impl = implementation(statuses);
  if (!status || status.isDeferred || !impl) return false;

  const board = boardColumns(statuses);
  const at = board.findIndex((s) => s.id === status.id);

  return at >= 0 && at >= board.findIndex((s) => s.id === impl.id);
}

/**
 * The column that feeds implementation(): the one whose own target() is the
 * implementation column, measured the same way implementation()'s own
 * fallback measures the awaiting-review column's feeder - off target(),
 * since that is what every forward dispatch actually reads, rather than the
 * structurally-next column. Null on a board with no implementation column,
 * and null where nothing's target() lands on it.
 *
 * Mirrors the server's Columns.SendBack.
 */
export function sendBack(statuses: Status[]): Status | null {
  const impl = implementation(statuses);
  if (!impl) return null;
  return statuses.find((s) => target(statuses, s)?.id === impl.id) ?? null;
}

/**
 * Where the keyboard lands when a picker opens on this column: one lane
 * along the board, in the direction that makes Enter, Enter walk it forward.
 *
 * From the last lane there is nowhere further on, so it lands one lane back
 * instead - and from a lane that is not on the board at all (deferred, or a
 * column the picker's caller no longer recognises), it lands on the first
 * lane, since there is no "next" to reason from. Null only when the board has
 * no other lane to offer - a single-column board, or one with none at all.
 */
export function landingFocus(statuses: Status[], statusId: number): number | null {
  const { lanes } = statusChoices(statuses);
  const at = lanes.findIndex((s) => s.id === statusId);

  if (at < 0) return lanes[0]?.id ?? null;
  if (at < lanes.length - 1) return lanes[at + 1].id;
  return lanes[at - 1]?.id ?? null;
}

/**
 * Which fill a ticket's type tile wears in a list that mixes columns: an
 * outline before work starts, solid while it is under way, and a tick once it
 * has landed.
 *
 * A terminal column is landed and a deferred one is an outline, since shelved
 * work has not started. Otherwise a column left of implementation() is an
 * outline, in board order, and every other open column is solid. A board with
 * no implementation column has nothing left of it, so every open column is
 * solid, and so is a status that is not known yet - a list is drawn before its
 * columns have loaded.
 *
 * A client-side reading with no server twin: nothing on the server asks it.
 */
export function tileFill(statuses: Status[], statusId: number | undefined): TileFill {
  const status = statuses.find((s) => s.id === statusId);
  if (!status) return 'solid';
  if (status.isTerminal) return 'landed';
  if (status.isDeferred) return 'outline';

  const impl = implementation(statuses);
  if (!impl) return 'solid';

  const board = boardColumns(statuses);
  return board.findIndex((s) => s.id === status.id) < board.findIndex((s) => s.id === impl.id)
    ? 'outline'
    : 'solid';
}
