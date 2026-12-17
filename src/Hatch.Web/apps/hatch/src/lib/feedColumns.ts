/* Which columns a project's feed may count, and which it suggests.

   A feed counts the epics waiting in the columns it is given. The server takes
   any column that is neither terminal nor deferred; the choices here are exactly
   those, in board order. The suggestion is read off the shape of the board, never
   off a column's name: a board's own names are its own. */

import { boardColumns } from './columns';
import type { Status } from '../types';

const inBoardOrder = (statuses: Status[]): Status[] => [...boardColumns(statuses)].sort((a, b) => a.sortOrder - b.sortOrder);

/** The columns a feed may count: every drawn column that is not terminal, in board order. */
export function feedColumnChoices(statuses: Status[]): Status[] {
  return inBoardOrder(statuses).filter((s) => !s.isTerminal);
}

/**
 * The columns a feed most likely means: those right of the first drawn column,
 * where an idea is first written down, and left of the first work-in-progress
 * column, where work begins. Ids, in board order. A board with no work-in-progress
 * column, or none with a column before it, suggests nothing rather than guess.
 */
export function suggestedFeedColumns(statuses: Status[]): number[] {
  const columns = inBoardOrder(statuses);
  const firstWip = columns.findIndex((s, i) => i > 0 && s.isWip && !s.isTerminal);
  if (firstWip < 0) return [];
  return columns.slice(1, firstWip).filter((s) => !s.isTerminal).map((s) => s.id);
}
