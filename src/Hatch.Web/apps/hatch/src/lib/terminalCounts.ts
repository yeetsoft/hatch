/* How many cards a terminal column holds in all, as the server counted them.

   The board page asks for each Done column's newest cards only, and the server
   sends the full count beside them (`Board.terminalCounts`). The column's
   header says that count, and the press that loads the rest is offered where
   the count is more than the cards that came back. It is a lib for the reason
   storiesOnEpics.ts gives: getting it slightly wrong has no visible symptom. */

import type { TerminalCount } from '../types';

/**
 * The cards a terminal column holds in all, over the projects in scope.
 *
 * @param counts `Board.terminalCounts`; undefined on a read that was not limited.
 * @param statusId The terminal column.
 * @param scopeKeys The project keys in scope; empty is every project, as `cardsInScope` has it.
 * @returns null where `counts` is undefined, since then every card came back
 *   and nothing is left out; 0 for a status with no entry.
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
