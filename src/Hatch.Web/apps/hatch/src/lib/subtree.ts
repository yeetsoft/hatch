/* What is under an issue, as the offers on its page want it.

   The close and remand offers (lib/closeSubtree.ts, lib/remand.ts) were written
   against the whole board's cards. The issue page no longer reads the board; it
   reads the cards under its own issue (`GET /api/issues?ancestorKey=`), which
   is every descendant at any depth and nothing else. That is all the offers
   look at, so the page hands them this and they stay as they were. */

import type { Board, IssueCard, Status } from '../types';

const numberOf = (key: string): number => Number(key.slice(key.lastIndexOf('-') + 1));

/**
 * The cards in the order the board gives them: by column, an expedited card
 * above the rest of its column, then rank, then the key. The search answers by
 * project and number, so the order the dialogs list is put back here.
 */
export function inBoardOrder(cards: readonly IssueCard[]): IssueCard[] {
  return [...cards].sort(
    (a, b) =>
      a.statusId - b.statusId ||
      Number(b.expedited) - Number(a.expedited) ||
      a.rank - b.rank ||
      a.projectKey.localeCompare(b.projectKey) ||
      numberOf(a.key) - numberOf(b.key),
  );
}

/**
 * The page's own card with what is under it, as the `Board` the offers take.
 * The issue's own card is there because `remandOffer` reads its title; the walk
 * never counts an issue as its own descendant.
 */
export function subtreeBoard(self: IssueCard, subtree: readonly IssueCard[], statuses: Status[]): Board {
  return { statuses, issues: [self, ...inBoardOrder(subtree)] };
}
