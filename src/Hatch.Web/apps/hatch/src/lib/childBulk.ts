/* Moving several children of an issue to one column at once, from the Progress
   section. What the confirmation says and what is sent live here, with plain
   cards and no DOM - the same reason lib/closeSubtree.ts is one - so the page is
   left with wiring that has no branch in it.

   The move takes the ticked children alone. The work beneath a child stays
   where it is, and the confirmation says so. */

import { bulkEditIssues } from '../api/client';
import { closeSubtree } from './closeSubtree';
import type { IssueBulkResult, IssueCard, Status } from '../types';

/** The ticked children that are still listed, in the order the section lists them.
    A tick for a child a reload no longer lists is dropped. */
export function tickedCards(children: IssueCard[], ticked: ReadonlySet<string>): IssueCard[] {
  return children.filter((child) => ticked.has(child.key));
}

/** The confirmation's title: the count and the column. */
export function moveTitle(count: number, column: Status): string {
  return `Move ${count} to ${column.name}?`;
}

/** What the confirmation names beside each child it lists. */
export interface MoveNotes {
  /** Already in the column: it stays as it is. */
  already: IssueCard[];
  /** Has open work beneath it, which does not move with it. */
  withWork: IssueCard[];
}

/**
 * Which ticked children the move changes nothing for, and which have work
 * beneath them that stays put. `cards` is every card under the page's issue, at
 * any depth: a child's own descendants are read off it.
 */
export function moveNotes(ticked: IssueCard[], target: Status, cards: IssueCard[], statuses: Status[]): MoveNotes {
  return {
    already: ticked.filter((child) => child.statusId === target.id),
    withWork: ticked.filter((child) => closeSubtree(cards, child.key, statuses).length > 0),
  };
}

/** One bulk edit naming every ticked key, then the page read again. The result
    is handed back so the page can say who was refused. */
export async function moveTicked(
  keys: string[],
  statusId: number,
  reload: () => Promise<void> | void,
): Promise<IssueBulkResult> {
  const result = await bulkEditIssues({ keys, statusId });
  await reload();
  return result;
}
