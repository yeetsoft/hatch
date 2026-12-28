/* How many cards a limited column holds in all, as the server counted them.

   The board page asks for each Done column's newest cards, and each Draft,
   Breakdown and Backlog column's first, and the server sends the full count
   beside them (`Board.terminalCounts`, `Board.columnCounts`). The column's
   header says that count, and the press that loads the rest is offered where
   the count is more than the cards that came back. It is a lib for the reason
   storiesOnEpics.ts gives: getting it slightly wrong has no visible symptom. */

import type { Board, TerminalCount } from '../types';

/**
 * Both count lists a read can carry, as one: `terminalCounts` for the Done
 * columns and `columnCounts` for the limited ones. They never name the same
 * status, so joining them loses nothing.
 *
 * @returns undefined where the board carries neither, that is, on a read that
 *   was not limited.
 */
export function countsOf(
  board: Pick<Board, 'terminalCounts' | 'columnCounts'> | null | undefined,
): TerminalCount[] | undefined {
  if (!board) return undefined;
  if (board.terminalCounts === undefined && board.columnCounts === undefined) return undefined;
  return [...(board.terminalCounts ?? []), ...(board.columnCounts ?? [])];
}

/**
 * The cards a column holds in all, over the projects in scope.
 *
 * @param counts `countsOf(board)`; undefined on a read that was not limited.
 * @param statusId The column.
 * @param scopeKeys The project keys in scope; empty is every project, as `cardsInScope` has it.
 * @returns null where `counts` is undefined, since then every card came back
 *   and nothing is left out; 0 for a status with no entry (a WIP or
 *   Deferred column, or one already loaded whole).
 */
export function fullCount(
  counts: TerminalCount[] | undefined,
  statusId: number,
  scopeKeys: string[],
): number | null {
  if (counts === undefined) return null;

  const scoped = scopeKeys.length === 0 ? null : new Set(scopeKeys);
  let total = 0;
  for (const entry of counts) {
    if (entry.statusId !== statusId) continue;
    if (scoped !== null && !scoped.has(entry.projectKey)) continue;
    total += entry.count;
  }
  return total;
}
