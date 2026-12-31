/* The Parking Lot: the lane under the board's columns where parked tickets
   stand. The server says which cards are parked and, where the page asks, keeps
   them apart from the columns (`GET /api/board?parked=`). This module is what
   the page does with that: what to ask for, what the strip says, what each cell
   draws, and where a card goes after a move made before the next read.

   It is a module rather than a block in BoardPage for the reason place.ts and
   storiesOnEpics.ts give: getting it slightly wrong has no visible symptom - a
   count reads a little off, or a card is missing from a lane nobody has open. */

import { isSettled } from './columns';
import { isFiltering } from './filter';
import type { CardFilter } from './filter';
import { lineage } from './lineage';
import type { LineageCard } from './lineage';
import { putBack } from './place';
import type { PriorityOwn } from './priority';
import { fullCount } from './terminalCounts';
import type { IssueCard, Parked, Project, Status, TerminalCount } from '../types';

/** `parked=` on the board read: how many are parked, or the cards as well. */
export type ParkedMode = 'counts' | 'cards';

/** Whether anything but the project picker is filtering. A count can be
    narrowed to a project; it cannot be narrowed by anything else. */
export const filtersBeyondProject = (filter: CardFilter): boolean => isFiltering({ ...filter, project: '' });

/** What the page asks the board read about parked cards. The stacked layout
    asks nothing, so they come back in their columns as they always have.
    Otherwise the cards are read while the lot is open or a filter needs them. */
export function parkedRead(stacked: boolean, open: boolean, filter: CardFilter): ParkedMode | undefined {
  if (stacked) return undefined;
  return open || filtersBeyondProject(filter) ? 'cards' : 'counts';
}

/** The `location.state` key the lot's open state is kept under, so Back finds
    it as it was and a fresh open starts closed. Nothing is stored. */
export const LOT_STATE = 'parkingLot';

export const readLotOpen = (state: unknown): boolean =>
  (state as Record<string, unknown> | null | undefined)?.[LOT_STATE] === true;

export const withLotOpen = (state: unknown, open: boolean): Record<string, unknown> => ({
  ...((state ?? {}) as Record<string, unknown>),
  [LOT_STATE]: open,
});

/** Every card the page holds: the columns' cards, the lot's, and one more it
    read for itself. A key is taken once, the first of those that holds it. */
export function everyCard(issues: IssueCard[], parked: IssueCard[] | undefined, extra: IssueCard | null): IssueCard[] {
  if (!parked?.length && !extra) return issues;

  const held = new Set(issues.map((card) => card.key));
  const rest = [...(parked ?? []), ...(extra ? [extra] : [])].filter((card) => {
    if (held.has(card.key)) return false;
    held.add(card.key);
    return true;
  });
  return rest.length === 0 ? issues : [...issues, ...rest];
}

/**
 * The two card lists after a move, painted before the next read.
 *
 * A card in the columns stays in the columns. A card in the lot stays in the
 * lot, unless it landed in a done or a deferred column, where nothing is parked.
 * A card the page holds in neither - read by key - joins the columns only there.
 *
 * @param placed Every card the move was worked out over, reordered.
 * @param key The card that moved.
 */
export function applyMove(
  board: { issues: IssueCard[]; parkedCards?: IssueCard[]; statuses: Status[] },
  placed: IssueCard[],
  key: string,
): { issues: IssueCard[]; parkedCards: IssueCard[] | undefined } {
  const inColumns = new Set(board.issues.map((card) => card.key));
  const statusId = placed.find((card) => card.key === key)?.statusId;
  const column = board.statuses.find((status) => status.id === statusId);
  const settled = column !== undefined && isSettled(column);

  const issues = placed
    .filter((card) => inColumns.has(card.key) || (card.key === key && settled))
    .map((card) => (card.key === key && settled && card.parked ? { ...card, parked: null } : card));

  // A drop is worked out over the columns' cards alone, so the lot is untouched.
  if (!board.parkedCards?.some((card) => card.key === key)) return { issues, parkedCards: board.parkedCards };

  const inLot = new Set(board.parkedCards.map((card) => card.key));
  return { issues, parkedCards: placed.filter((card) => inLot.has(card.key) && !(card.key === key && settled)) };
}

/** What a level change repaints of the board. */
export interface LevelPaint {
  issues: IssueCard[];
  parkedCards: IssueCard[] | undefined;
  parkedCounts: TerminalCount[];
  columnCounts: TerminalCount[] | undefined;
  /** The card as the board now holds it. */
  card: IssueCard;
}

/**
 * The card as a new level of its own would leave it, or null where the page
 * cannot say: an `inherit` under a parent it does not hold.
 */
function levelled(card: IssueCard, next: PriorityOwn, all: IssueCard[], settled: boolean, now: string): IssueCard | null {
  const parent = card.parentKey === null ? undefined : all.find((c) => c.key === card.parentKey);
  if (next === 'inherit' && card.parentKey !== null && !parent) return null;

  const priority = next !== 'inherit' ? next : (parent?.priority ?? 'normal');
  const from =
    next !== 'inherit' || !parent || priority === 'normal'
      ? null
      : parent.priorityOwn === 'inherit'
        ? parent.priorityFrom
        : parent.key;

  const byProject = card.projectPriority === 'paused';
  let parked: Parked | null = null;
  if (!settled && (byProject || priority === 'paused')) {
    const pause = byProject ? 'project' : next === 'paused' ? 'own' : 'ancestor';
    parked = { pause, from: pause === 'ancestor' ? from : null, since: now, by: null };
  }

  return {
    ...card,
    priority,
    priorityOwn: next,
    priorityFrom: from,
    expedited: priority === 'expedited' || priority === 'emergency',
    parked,
  };
}

/** One column and project's count moved by `by`. An entry that is not there is
    added by a rise, and left alone by a fall. */
function bump(counts: TerminalCount[], card: IssueCard, by: number): TerminalCount[] {
  const mine = (c: TerminalCount) => c.statusId === card.statusId && c.projectKey === card.projectKey;
  if (!counts.some(mine)) {
    return by > 0 ? [...counts, { statusId: card.statusId, projectKey: card.projectKey, count: by }] : counts;
  }
  return counts.flatMap((c) => {
    if (!mine(c)) return [c];
    return c.count + by > 0 ? [{ ...c, count: c.count + by }] : [];
  });
}

/**
 * The board after a card is given a level of its own, painted before the next
 * read: into the lot where that parks it, and back to its column where it stops
 * being parked. Null where the card stays where it is.
 *
 * @param card The card as the page holds it: in the columns, in the lot, or read by key.
 * @param all Every card the page holds, for finding its parent.
 * @param now When a parking painted here began, ISO 8601.
 * @param dots The stories an epic draws as dots: they go where their epic goes,
 *   and are never counted. Only those in the list the epic leaves go with it,
 *   so one held past the done horizon is not drawn twice.
 */
export function applyLevel(
  board: {
    issues: IssueCard[];
    parkedCards?: IssueCard[];
    parkedCounts?: TerminalCount[];
    columnCounts?: TerminalCount[];
    statuses: Status[];
  },
  card: IssueCard,
  next: PriorityOwn,
  all: IssueCard[],
  now: string,
  dots: IssueCard[] = [],
): LevelPaint | null {
  // No counts means the read asked nothing about parked cards: the stacked board.
  if (board.parkedCounts === undefined) return null;

  const settled = isSettled(board.statuses.find((s) => s.id === card.statusId));
  const painted = levelled(card, next, all, settled, now);
  if (!painted || !!painted.parked === !!card.parked) return null;

  const parking = !!painted.parked;
  const leaving = new Set((parking ? board.issues : (board.parkedCards ?? [])).map((c) => c.key));
  const moving = [painted, ...dots.filter((c) => leaving.has(c.key))];
  const keys = new Set(moving.map((c) => c.key));
  const stay = (list: IssueCard[]) => list.filter((c) => !keys.has(c.key));
  const join = (list: IssueCard[]) => moving.reduce(putBack, stay(list));

  // A column with no count for any project is not a limited one, and gets none.
  const limited = board.columnCounts?.some((c) => c.statusId === card.statusId) ?? false;

  return {
    issues: parking ? stay(board.issues) : join(board.issues),
    parkedCards: board.parkedCards && (parking ? join(board.parkedCards) : stay(board.parkedCards)),
    parkedCounts: bump(board.parkedCounts, card, parking ? 1 : -1),
    columnCounts: limited ? bump(board.columnCounts!, card, parking ? -1 : 1) : board.columnCounts,
    card: painted,
  };
}

/** The columns the lot has a cell under: every drawn column but a done one. */
export const lotStatuses = (columns: Status[]): Status[] => columns.filter((status) => !status.isTerminal);

/**
 * The cards the lot draws with no filter on, out of `parked`: not the stories an
 * epic draws as dots, and none standing in a column with no cell.
 *
 * A dot comes with its parked epic and is never cut, so where the epic itself is
 * past the cut its stories are here with no card to sit on. They are left out
 * too, until "Show all" brings the epic.
 *
 * @param parked The lot's cards, scoped.
 * @param carried The keys `carried()` draws as dots.
 * @param all Every card the page holds, for finding a story's epic.
 */
export function lotCards(
  parked: IssueCard[],
  columns: Status[],
  carried: Set<string>,
  all: IssueCard[],
  projectsByKey: Map<string, Project>,
): IssueCard[] {
  const cells = new Set(lotStatuses(columns).map((status) => status.id));
  const held = new Set(all.map((card) => card.key));
  const strayDot = (card: IssueCard): boolean =>
    card.type === 'story' &&
    card.parentKey !== null &&
    !held.has(card.parentKey) &&
    (card.parked == null || card.parked.from === card.parentKey) &&
    projectsByKey.get(card.projectKey)?.storiesOnEpics === true;

  return parked.filter((card) => cells.has(card.statusId) && !carried.has(card.key) && !strayDot(card));
}

/** One column's share of the lot. */
export interface LotCell {
  status: Status;
  /** The column's place among the drawn ones, from 0: its grid track. */
  track: number;
  cards: LineageCard[];
  /** How many of this column's parked cards the read left out - 0 where none. */
  unloaded: number;
  /** What the column holds parked in all, which "Show all" names. */
  total: number;
}

export interface Lot {
  /** What the strip says is parked: in the picked project, or matching the filter. */
  count: number;
  /** Where they stand, in board order, the columns with none left out. */
  where: { statusId: number; name: string; count: number }[];
  /** Every ticket in view is parked. */
  everything: boolean;
  cells: LotCell[];
}

/**
 * What the strip and the cells draw, or null where there is no strip: nothing is
 * parked in the tab's scope.
 */
export function parkingLot({
  columns,
  parkedCounts,
  columnCounts,
  loaded,
  cards,
  matched,
  all,
  columnCards,
  scopeKeys,
  filter,
}: {
  /** The drawn columns, `boardColumns(statuses)`. */
  columns: Status[];
  /** `Board.parkedCounts` - undefined where the read did not ask. */
  parkedCounts: TerminalCount[] | undefined;
  /** `countsOf(board)`: how many cards each limited or done column holds. */
  columnCounts: TerminalCount[] | undefined;
  /** The parked cards have landed. */
  loaded: boolean;
  /** `lotCards(...)`: what the lot holds, unfiltered. */
  cards: IssueCard[];
  /** The ones of `cards` the filter lets through. */
  matched: IssueCard[];
  /** Every card the page holds, scoped, for ancestry. */
  all: IssueCard[];
  /** The columns' own cards, scoped and unfiltered. */
  columnCards: IssueCard[];
  scopeKeys: string[];
  filter: CardFilter;
}): Lot | null {
  const counts = parkedCounts ?? [];
  const statuses = lotStatuses(columns);
  const inScope = statuses.map((status) => fullCount(counts, status.id, scopeKeys) ?? 0);
  if (inScope.every((count) => count === 0)) return null;

  const picked = filter.project === '' ? scopeKeys : [filter.project];
  // Counted off the cards only where a count cannot answer, and they are here.
  const byCards = loaded && filtersBeyondProject(filter);

  const cells = statuses.map((status, i): LotCell => {
    const here = matched.filter((card) => card.statusId === status.id);
    const held = cards.filter((card) => card.statusId === status.id).length;
    return {
      status,
      track: columns.indexOf(status),
      cards: lineage(all, here),
      unloaded: loaded ? Math.max(0, inScope[i] - held) : 0,
      total: inScope[i],
    };
  });

  const where = cells
    .map((cell) => ({
      statusId: cell.status.id,
      name: cell.status.name,
      count: byCards ? cell.cards.length : (fullCount(counts, cell.status.id, picked) ?? 0),
    }))
    .filter((entry) => entry.count > 0);

  const parkedInPicked = statuses.some((status) => (fullCount(counts, status.id, picked) ?? 0) > 0);
  const empty = statuses.every(
    (status) =>
      (fullCount(columnCounts, status.id, picked) ?? 0) === 0 &&
      !columnCards.some(
        (card) => card.statusId === status.id && (filter.project === '' || card.projectKey === filter.project),
      ),
  );

  return {
    count: where.reduce((sum, entry) => sum + entry.count, 0),
    where,
    everything: parkedInPicked && empty,
    cells,
  };
}

/** The strip's count, in words. */
export const lotCountWords = (count: number): string => (count === 0 ? 'none match the filter' : `${count} parked`);

/** Where the parked cards stand, as the strip says it. */
export const lotWhereWords = (where: Lot['where']): string =>
  where.map((entry) => `${entry.name} ${entry.count}`).join(' · ');

export const lotNote = (everything: boolean): string =>
  everything ? 'Everything in view is parked' : 'Nothing here is worked, counted or timed';
