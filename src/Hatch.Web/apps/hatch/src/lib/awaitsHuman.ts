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
import { isReadyHumanWork } from './humanWorkState';
import type { IssueCard, Status } from '../types';

/**
 * The key of every card that is open, is not itself human work, and has a
 * ready human-work card anywhere beneath it.
 *
 * Ready is the server's reading (`humanWorkState`): blocked human work waits on
 * other work and not on a person, so it rings nothing above it.
 *
 * "Open" is the board's own word for it: not in a terminal column and not in a
 * deferred one (`isSettled`). "Human" is the card's effective value, which the
 * API has already resolved down the lineage, so no ancestor walk is needed to
 * read it. `local` is somebody working outside the runners, not a person the
 * runners are waiting on, so it neither marks its ancestors nor is spared the
 * border itself.
 *
 * A parked human-work card is never ready, so it marks nothing. It is still
 * walked through, as a settled card is.
 *
 * The walk goes up from each ready human card rather than down from each card,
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
    if (!isReadyHumanWork(card)) continue;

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

/**
 * The open human-work cards nearest beneath `key`, at any depth, in the order
 * `cards` holds them.
 *
 * It answers "what human work is waiting beneath this issue" for the peek and
 * the issue page, and is a module for the same reason `awaitingHuman` is: the
 * test run can ask it with plain cards.
 *
 * "Nearest" means no other open human-work card stands between the card and
 * `key`. The walk goes down generation by generation and stops at a card it
 * returns, so a human story under an agent epic is returned alone and its own
 * tasks are left out; ask with the story's key to get them. A settled card
 * (done, won't do or deferred) and an agent or local card are walked through,
 * so a human task under a done story is still found. `local` is somebody
 * working outside the runners, not a person the runners wait on, so it is
 * never returned.
 *
 * `key` itself is never returned, an unknown key returns nothing, and a card
 * is walked once, so a parent cycle ends rather than spins. The result is the
 * cards filtered in their given order, not the order the walk met them.
 */
export function humanWorkBeneath(cards: IssueCard[], statuses: Status[], key: string): IssueCard[] {
  const statusById = new Map<number, Status>();
  for (const status of statuses) statusById.set(status.id, status);

  const open = (card: IssueCard) => !isSettled(statusById.get(card.statusId));

  const children = new Map<string, IssueCard[]>();
  for (const card of cards) {
    if (card.parentKey === null) continue;
    const siblings = children.get(card.parentKey);
    if (siblings) siblings.push(card);
    else children.set(card.parentKey, [card]);
  }

  const seen = new Set<string>([key]);
  const found = new Set<string>();
  let generation = [key];
  while (generation.length > 0) {
    const next: string[] = [];
    for (const parentKey of generation) {
      for (const child of children.get(parentKey) ?? []) {
        if (seen.has(child.key)) continue;
        seen.add(child.key);
        if (open(child) && isHumanWork(child.humanWork) && !child.parked) found.add(child.key);
        else next.push(child.key);
      }
    }
    generation = next;
  }
  return cards.filter((card) => found.has(card.key));
}

/**
 * The key of every card that has open human work anywhere beneath it, whatever
 * the card is itself.
 *
 * It answers "which way do I drill" for the issue page: the Progress section
 * and each child row mark the way to human work. That is a wider question than
 * `awaitingHuman` asks, which spares a settled or a human card because the
 * board's border says "the runners ran out of work here". A Done story above
 * an open human task, and a human story above another human task, still lead
 * somewhere a person has to go, so both are returned here.
 *
 * Open, human and local mean what they mean in `awaitingHuman`, but ready or
 * blocked is not asked: any open human work counts. `local` work is never the
 * human work beneath anything. The climb is the same too, up from
 * each open human card with a per-climb `seen` set, so a parent cycle ends and
 * a parent the board does not hold ends the climb. For any key, membership
 * agrees with `humanWorkBeneath(cards, statuses, key).length > 0`.
 */
export function aboveHumanWork(cards: IssueCard[], statuses: Status[]): Set<string> {
  const byKey = new Map<string, IssueCard>();
  for (const card of cards) byKey.set(card.key, card);

  const statusById = new Map<number, Status>();
  for (const status of statuses) statusById.set(status.id, status);

  const open = (card: IssueCard) => !isSettled(statusById.get(card.statusId));

  const above = new Set<string>();
  for (const card of cards) {
    if (!isHumanWork(card.humanWork) || !open(card) || card.parked) continue;

    const seen = new Set<string>([card.key]);
    let parentKey = card.parentKey;
    while (parentKey !== null && !seen.has(parentKey)) {
      seen.add(parentKey);
      const parent = byKey.get(parentKey);
      if (!parent) break;
      above.add(parent.key);
      parentKey = parent.parentKey;
    }
  }
  return above;
}
