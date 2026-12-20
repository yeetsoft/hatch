/* Which cards are held up by human work somewhere beneath them.

   An epic whose last open story is a person's own work reads, on the board, as
   an epic like any other: nothing on it says the runners have run out of
   things to do and it is waiting on somebody. The board now draws a border on
   it, and this module is the whole of the question - which cards wear it.

   It is a module, and not a few lines in BoardPage, so the test run can ask it
   with plain cards and no DOM, the same reason closeSubtree.ts is one.
 */
import { isSettled } from './columns';
import { isHumanWork } from './humanWork';
import type { IssueCard, Status } from '../types';

/**
 * The key of every card that is open, is not itself human work, and has an
 * open human-work card anywhere beneath it.
 *
 * "Open" is the board's own word for it: not in a terminal column and not in a
 * deferred one (`isSettled`). "Human" is the card's effective value, which the
 * API has already resolved down the lineage, so no ancestor walk is needed to
 * read it. `local` is somebody working outside the runners, not a person the
 * runners are waiting on, so it neither marks its ancestors nor is spared the
 * border itself.
 *
 * The walk goes up from each open human card rather than down from each card,
 * so one pass over the list answers for every card on the board. It climbs
 * *through* a settled or a human ancestor without marking it: an epic above a
 * Done story is still waiting on the human work two levels down.
 *
 * `cards` is whatever the board holds, already narrowed to the reader's scope.
 * A parent key that is not in it ends the climb, so work the board cannot see
 * adds nothing.
 */
export function awaitingHuman(cards: IssueCard[], statuses: Status[]): Set<string> {
  const byKey = new Map<string, IssueCard>();
  for (const card of cards) byKey.set(card.key, card);

  const statusById = new Map<number, Status>();
  for (const status of statuses) statusById.set(status.id, status);

  const open = (card: IssueCard) => !isSettled(statusById.get(card.statusId));

  const awaiting = new Set<string>();
  for (const card of cards) {
    if (!isHumanWork(card.humanWork) || !open(card)) continue;

    // Per climb, and seeded with the card itself: parenting refuses a loop,
    // but one that got in some other way must make this return a wrong answer
    // rather than spin the browser. Same reason closeSubtree carries one.
    const seen = new Set<string>([card.key]);
    let parentKey = card.parentKey;
    while (parentKey !== null && !seen.has(parentKey)) {
      seen.add(parentKey);
      const parent = byKey.get(parentKey);
      if (!parent) break;
      if (open(parent) && !isHumanWork(parent.humanWork)) awaiting.add(parent.key);
      parentKey = parent.parentKey;
    }
  }
  return awaiting;
}
