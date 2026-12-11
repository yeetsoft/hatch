/* Which column is which, read off the board's own flags. The sample flags
   none of the merge columns, so the rules fall back to the board's shape. */

import type { Issue, Status } from '../../../types';
import type { DemoState } from '../state';

/** The columns in board order. */
export function columnsOf(state: DemoState): Status[] {
  return [...state.statuses].sort((a, b) => a.sortOrder - b.sortOrder || a.id - b.id);
}

/** A column that no work is carried out of: finished or parked. */
export function isClosedOut(status: Status | undefined): boolean {
  return status === undefined || status.isTerminal || status.isDeferred;
}

/** Whether `issue` stands outside the terminal and deferred columns. */
export function isOpen(state: DemoState, issue: Issue): boolean {
  return !isClosedOut(state.statuses.find((status) => status.id === issue.statusId));
}

/** The column to the right of `status` that is not deferred, or null at the end. */
export function nextColumn(state: DemoState, status: Status): Status | null {
  return columnsOf(state).find((other) => other.sortOrder > status.sortOrder && !other.isDeferred) ?? null;
}

/** The review column: the one that merges pull requests and the column before
    it, or with none flagged, the column before the first terminal one. */
export function reviewColumns(state: DemoState): Status[] {
  const lane = columnsOf(state).filter((status) => !status.isDeferred);
  const merge = lane.findIndex((status) => status.mergesPullRequest);
  if (merge >= 0) return lane.slice(Math.max(0, merge - 1), merge + 1);
  const terminal = lane.findIndex((status) => status.isTerminal);
  return terminal > 0 ? [lane[terminal - 1]] : [];
}

/** The column where code gets written: the flagged one, else the one just left of review. */
export function implementationColumn(state: DemoState): Status | null {
  const flagged = state.statuses.find((status) => status.isImplementation && !status.isTerminal && !status.isDeferred);
  if (flagged !== undefined) return flagged;
  const review = reviewColumns(state)[0];
  if (review === undefined) return null;
  const lane = columnsOf(state).filter((status) => !status.isDeferred);
  const at = lane.findIndex((status) => status.id === review.id);
  return at > 0 ? lane[at - 1] : null;
}
