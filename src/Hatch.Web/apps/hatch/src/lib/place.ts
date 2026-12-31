/* Where a dragged card landed.

   The board hands the server two neighbours and never a rank - the server owns
   the number (docs/hatch.md, "Rank computation") - so this module's whole
   job is to turn "dropped on that card" into "between these two", and to
   produce the reordered list to paint before the request comes back.

   It is a module rather than a function inside BoardPage for one reason: the
   board can be filtered now, and a drop has to be read against the cards the
   operator can actually see. "Put it under that one" means under the card on
   screen, not under whatever hidden row happens to sit at the same index. That
   distinction has no visible symptom when it is wrong - the card simply lands
   somewhere slightly surprising - which is exactly the kind of thing worth
   having tests for. */

import type { IssueCard } from '../types';

/** Prefixes a column's droppable id, so an empty column is still a drop target. */
export const COLUMN = 'column:';

/** The dream cloud's droppable id. Not a column and not a card: `targetStatusId`
    reads it as no column, so `place` places nothing on it, and a drop there is
    the board's to answer with a question rather than a move. */
export const CLOUD = 'remand-cloud';

export const columnDroppableId = (statusId: number): string => `${COLUMN}${statusId}`;

export interface Placement {
  key: string;
  statusId: number;
  /** The card immediately above the drop, or null at the top of the column. */
  afterKey: string | null;
  /** The card immediately below it, or null at the bottom. */
  beforeKey: string | null;
  /** Every card on the board, reordered - what the browser paints while the request is in flight. */
  issues: IssueCard[];
}

/**
 * Which column something is being dragged over: the column itself when the
 * cursor is over empty space in one, or the column of the card under it.
 *
 * Also what the board highlights during a drag, which is the other reason this
 * is separate from `place` - the highlight has to update on every move, and
 * nothing about it should compute a placement.
 */
export function targetStatusId(overId: string | null | undefined, cards: IssueCard[]): number | null {
  if (!overId) return null;

  if (overId.startsWith(COLUMN)) {
    const id = Number(overId.slice(COLUMN.length));
    return Number.isFinite(id) ? id : null;
  }

  return cards.find((card) => card.key === overId)?.statusId ?? null;
}

/**
 * Reads a drop.
 *
 * @param all Every card on the board, in board order (grouped by column, ranked within it).
 * @param visible The cards the filter is currently drawing - the ones a drop is aimed at.
 * @param limited The columns with cards not loaded. A drop on one of these, rather than on a
 *   card, goes to its true bottom: the server reads no neighbours as the bottom of the whole column.
 * @returns The placement, or null when the drop changed nothing.
 */
export function place(
  all: IssueCard[],
  visible: IssueCard[],
  activeId: string,
  overId: string | null | undefined,
  limited: ReadonlySet<number> = new Set(),
): Placement | null {
  const card = all.find((i) => i.key === activeId);
  if (!card) return null;

  const statusId = targetStatusId(overId, all);
  if (statusId === null) return null;

  const onCard = !!overId && !overId.startsWith(COLUMN);
  const overCard = onCard ? all.find((i) => i.key === overId) ?? null : null;
  if (onCard && !overCard) return null;

  // Dropped on itself, which is what dnd-kit reports for most of a drag that
  // has not left home yet. Nothing moved.
  if (overCard?.key === activeId) return null;

  // The target column as the operator sees it, with the moving card lifted out
  // of it - every index below is an index into this list.
  const column = visible.filter((i) => i.statusId === statusId && i.key !== activeId);
  const from = visible.filter((i) => i.statusId === statusId).findIndex((i) => i.key === activeId);

  if (!overCard && limited.has(statusId)) {
    // Dropped on the bottom of a column that has cards past the loaded ones: the
    // loaded bottom is not the bottom. No neighbours says so to the server, and
    // the card is painted last of the loaded ones until the next read puts it right.
    // Not a same-slot no-op even when it is already last of the loaded cards.
    return { key: activeId, statusId, afterKey: null, beforeKey: null, issues: reorder(all, card, statusId, null, null) };
  }

  let at: number;
  if (overCard) {
    const over = column.findIndex((i) => i.key === overCard.key);
    if (over < 0) return null;

    // Dropped on a card: it takes that card's place, which means landing below
    // it when it came from above and above it otherwise - the gesture reads as
    // pushing the other card out of the way in the direction of travel.
    at = card.statusId === statusId && from >= 0 && from < over + 1 ? over + 1 : over;
  } else {
    // Dropped on the column rather than on a card: the bottom of it.
    at = column.length;
  }

  // Same column, same slot. Nothing moved, and reporting a move would cost a
  // request and a repaint to arrive back where it started.
  if (card.statusId === statusId && at === from) return null;

  const afterKey = at > 0 ? column[at - 1].key : null;
  const beforeKey = at < column.length ? column[at].key : null;

  return { key: activeId, statusId, afterKey, beforeKey, issues: reorder(all, card, statusId, afterKey, beforeKey) };
}

/** A project's band, as `Dispatch.ProjectBand` reads it: expedited and low are
    their own, and anything else - normal, or a level this browser does not
    know - is normal, so no card can fall out of every tier. */
const band = (level: string | null | undefined): string =>
  level === 'expedited' || level === 'low' ? level : 'normal';

/** The fourteen tiers, in `Dispatch.ProjectTiers()`'s order. */
const TIERS: Array<(i: IssueCard) => boolean> = [
  (i) => i.priority === 'emergency' && i.projectPriority !== 'paused',
  ...(['expedited', 'normal', 'low'] as const).flatMap((projectBand) =>
    (['expedited', 'normal', 'low', 'economy'] as const).map(
      (level) => (i: IssueCard) =>
        i.priority === level && i.projectPriority !== 'paused' && band(i.projectPriority) === projectBand,
    ),
  ),
  (i) => i.priority === 'paused' || i.projectPriority === 'paused',
];

/**
 * The board as it will look, applied optimistically so the card does not spring
 * back under the cursor for a round trip.
 *
 * Positioned by its neighbours' keys rather than by an index, which is what
 * keeps it right while a filter is on: the index the operator dropped at is an
 * index into what they could see, and the array being rebuilt here holds
 * everything.
 *
 * It is the server's own two steps, in the server's own order - place the card
 * in the column's *rank* order, then float the emergency and expedited cards
 * to the top of it, most severe first. Nothing here computes a rank; the
 * number is still the server's (docs/hatch.md, "Rank computation") and this
 * only mirrors where that number will land the card. Doing the float first,
 * or placing by the order on screen rather than by rank, gives a different
 * answer the moment a column holds a card above normal - and a card that has
 * to jump once the refetch arrives is a board the operator stops trusting.
 *
 * The float itself is fourteen tiers, `Dispatch.ProjectTiers()`/`BoardController.Sort`'s
 * own order: emergency in an unpaused project; then, for an expedited project,
 * a normal one and then a low one, expedited, normal, low and economy; then
 * paused - an issue's own level or its project's, either one.
 *
 * Inside each tier the card a failing trunk names goes first (`fixFirst`), the
 * server's own "fix issue first" between the tier and the rank. The priority
 * is untouched; a card dropped above that card rests below it, as the refetch
 * would have it.
 */
function reorder(
  all: IssueCard[],
  card: IssueCard,
  statusId: number,
  afterKey: string | null,
  beforeKey: string | null,
): IssueCard[] {
  const moved: IssueCard = { ...card, statusId };
  // The age was worked out for the column the card has left. Carried over, a
  // dropped card would wear a chip that is wrong for its new column until the
  // refetch; a rank move inside one column is still the same stay.
  if (statusId !== card.statusId) {
    moved.aged = false;
    delete moved.enteredColumnAt;
    delete moved.pausedSeconds;
  }
  const rest = all.filter((i) => i.key !== card.key);

  /* The target column as the rank sees it, which is the board's own order with
     the float undone. Sort is stable, so two cards sharing a rank keep the
     order the server served them in. */
  const ranked = rest.filter((i) => i.statusId === statusId).sort((a, b) => a.rank - b.rank);

  ranked.splice(insertionIndex(ranked, afterKey, beforeKey), 0, moved);

  // And then the float, exactly as the board read applies it: emergency in an
  // unpaused project first, then each issue level crossed with its project's
  // band - expedited, normal, then low - then paused, issue or project, last -
  // (rank, id) within each tier, mirroring the server's
  // (Dispatch.TierRank, Rank, Id).
  const ordered = TIERS.flatMap((holds) => fixFirst(ranked.filter(holds)));

  /* Written back into the slots the column already occupies, so the array stays
     grouped by column the way the server hands it over. A column with nothing
     in it has no slot to write into, and the card goes on the end - which is
     where a card moved into an empty column belongs either way. */
  const head = rest.findIndex((i) => i.statusId === statusId);
  if (head < 0) return [...rest, ...ordered];

  const out: IssueCard[] = [];
  rest.forEach((i, at) => {
    if (at === head) out.push(...ordered);
    if (i.statusId !== statusId) out.push(i);
  });

  return out;
}

/**
 * The list with `card` in its column where its rank and tier put it, for a card
 * that was not in the list, or is coming back to it: the first card of greater
 * rank is the one it goes above.
 */
export function putBack(issues: IssueCard[], card: IssueCard): IssueCard[] {
  const above = issues
    .filter((i) => i.statusId === card.statusId && i.key !== card.key && i.rank > card.rank)
    .sort((a, b) => a.rank - b.rank)[0];

  return reorder(issues, card, card.statusId, null, above?.key ?? null);
}

/** Whether a failing trunk names this card as its fix. */
const hasFix = (i: IssueCard): boolean => (i.trunkFix?.length ?? 0) > 0;

/**
 * One tier's cards with the ones a failing trunk names first, each group still
 * in the order it came in - the server's stable sort on "is a fix issue". It
 * computes no rank and decides nothing the server does not.
 */
function fixFirst(tier: IssueCard[]): IssueCard[] {
  return [...tier.filter(hasFix), ...tier.filter((i) => !hasFix(i))];
}

/**
 * Where in the rank-ordered column the card lands - `RankService.InsertionIndex`,
 * read from the other end of the wire.
 *
 * `beforeKey` is trusted ahead of `afterKey` because that is the order the
 * server tries them in, and with a filter on the two are not always adjacent:
 * a card dropped between two visible neighbours with hidden rows between them
 * lands under the hidden ones, because that is what the server will do with it.
 */
function insertionIndex(ranked: IssueCard[], afterKey: string | null, beforeKey: string | null): number {
  const before = beforeKey ? ranked.findIndex((i) => i.key === beforeKey) : -1;
  if (before >= 0) return before;

  const after = afterKey ? ranked.findIndex((i) => i.key === afterKey) : -1;
  if (after >= 0) return after + 1;

  // No neighbours, or neighbours that have since moved out of this column: the
  // bottom is the honest place for a card whose requested position is gone.
  return ranked.length;
}

/**
 * Where a card sent to a column - by a press, not a drag - lands: the foot of
 * it, the same place the server puts a card sent with no position
 * (`RankService.PlaceAsync`), the issue page's status bar puts one
 * (`IssuesController.StageEditAsync`), and `hatch move` puts one.
 *
 * Every card is passed for both of `place`'s list arguments, not a filtered
 * one, so a card sent to a column goes under everything already in it rather
 * than under only what a filter happens to be showing.
 */
export function sendTo(all: IssueCard[], key: string, statusId: number): Placement | null {
  return place(all, all, key, columnDroppableId(statusId));
}

/**
 * Where a card sits in its own column, as the request that would put it back.
 *
 * Read off the board before a drop, so an undo can name the same two
 * neighbours the card had. By rank rather than by what is on screen - the
 * board floats expedited cards to the top, and the server places a card by
 * rank - and over every card rather than the filtered list, because the server
 * orders over the whole column. `insertionIndex` tries `beforeKey` first and
 * then `afterKey`, so when one neighbour has since left the column the card
 * still lands beside the other.
 *
 * `fromStatusId` is left for the caller: it is the column the card is dropped
 * *into*, which is not something the card's own column can say.
 *
 * @returns null when no card on the board has that key.
 */
export function restorePoint(
  all: IssueCard[],
  key: string,
): { statusId: number; afterKey: string | null; beforeKey: string | null } | null {
  const card = all.find((i) => i.key === key);
  if (!card) return null;

  // Sort is stable, so two cards sharing a rank keep the order they were served in.
  const column = all.filter((i) => i.statusId === card.statusId).sort((a, b) => a.rank - b.rank);
  const at = column.findIndex((i) => i.key === key);

  return {
    statusId: card.statusId,
    afterKey: column[at - 1]?.key ?? null,
    beforeKey: column[at + 1]?.key ?? null,
  };
}
