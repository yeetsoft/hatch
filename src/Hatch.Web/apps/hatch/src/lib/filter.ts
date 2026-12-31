/* The board's filter: which types to draw, and a search box.

   Deliberately dumb, and dumb in a stated way - the board already holds every
   issue in the house in the browser (BoardDto is one request, unpaged), so this
   is a pass over an array rather than a round trip, and it can afford to be
   obvious. Anything cleverer - fuzzy matching, ranking, stemming - would make
   "why is that card not showing" a question with no answer.

   Filtering is the browser's, not the server's, on purpose: the filter is a
   view of the board, and a board that refetched on every keystroke would drop
   the drag it was in the middle of. */

import { UNASSIGNED, assigneeToken, compareAssignees } from './assignee';
import { CATEGORIES } from './category';
import { toggleChoice } from './checklist';
import { isReadyHumanWork } from './humanWorkState';
import { needsPerson } from './queue';
import { ISSUE_TYPES } from '../types';
import type { Assignee, IssueCard, IssueType, QueueEntry } from '../types';

export interface CardFilter {
  /** The types to draw, in `ISSUE_TYPES` order, and may be empty. There is no
      "empty means all": empty means none, and the board says so. */
  types: IssueType[];
  /** What was typed in the search box, raw. */
  query: string;
  /** Only the cards a person has to move: human work (not local), a question
      nobody has answered, or a queue row no pass and no live runner will move
      (`needsPerson`). Its own switch rather than a search term, because "what
      is waiting on me" is the question an operator opens the board with when
      the loop has stopped moving. The queue-row part needs the queue read,
      which the board loads while this is on; human work and questions do not.
      Not remembered between visits. */
  needsPerson: boolean;
  /** Whose cards to draw: `''` is everybody's, `UNASSIGNED` is the ones nobody
      owns, and anything else is one identity's token (lib/assignee.ts).

      A string rather than an `Assignee | null | undefined`, because a <select>
      holds a string and the three states have to be told apart - and "nobody"
      is a choice somebody makes, not the absence of one. */
  assignee: string;
  /** Which category of card to draw: `''` is any, otherwise `feature`, `bug` or
      `none`, matched against the card's own `category ?? 'none'` - never its
      type, so a bug-type ticket with no category is under None, as the search
      reads it. A string for the same reason `assignee` is. Not remembered
      between visits, as the assignee is not. */
  category: string;
  /** Who filed the cards to draw, matched against `IssueCard.createdBy` - a
      person's name or a key's. `null` is everyone, the default and unlit; an
      array is exactly these names, and `[]` is none, which leaves the board
      blank on purpose as Types' None does. A list holding every name on offer
      is `null` (`filedByChange`, `scrubbedFiledBy`), so "all" has one spelling.
      Not remembered between visits, as the assignee is not. */
  filedBy: string[] | null;
  /** Which project's cards to draw, by key - `''` is every project's. The
      URL's project wins when the URL names one; absent, it is this browser's
      last choice (`readBoardProject`/`initialProject`, below) - a pasted link
      always wins. */
  project: string;
  /** How contributions - cards carrying a record that they came from outside -
      are drawn: with everything, alone, or not at all. Remembered between
      visits as the types are (`readBoardContributions`). */
  contributions: ContributionChoice;
}

/** The three ways the board can treat contributions. */
export type ContributionChoice = 'all' | 'only' | 'hidden';

export const CONTRIBUTION_CHOICES: ContributionChoice[] = ['all', 'only', 'hidden'];

/** The types a browser's first visit opens the board on, and what Reset returns
    to: every type, every column saying what it holds. After that the board opens
    on the types last chosen in that browser (`readBoardTypes`). */
export const DEFAULT_TYPES: IssueType[] = [...ISSUE_TYPES];

/** What a browser's first visit opens the board on, and what Reset returns to.
    The types are remembered between visits; the rest of this opens as it is
    here. */
export const DEFAULT_FILTER: CardFilter = {
  types: DEFAULT_TYPES,
  query: '',
  needsPerson: false,
  assignee: '',
  category: '',
  filedBy: null,
  project: '',
  contributions: 'all',
};

/** Where the chosen types are persisted - namespaced next to
    `hatch.board.phone-view` (lib/phoneBoard.ts). */
export const BOARD_TYPES_STORAGE_KEY = 'hatch.board.types';

/** The types the board knew before `work`, in any order: all nine, or the eight before
    `shaping` too, or the seven before `screening` too, or the six before `brainstorm` too, or the five before `ambition` too. A
    browser that saved one of those lists was saying "every type", and it still is. */
const isEveryOlderType = (stored: unknown[]): boolean => {
  const nine = ISSUE_TYPES.filter((type) => type !== 'work');
  const eight = nine.filter((type) => type !== 'shaping');
  const seven = eight.filter((type) => type !== 'screening');
  const six = seven.filter((type) => type !== 'brainstorm');
  const five = six.filter((type) => type !== 'ambition');
  return [nine, eight, seven, six, five].some((older) => stored.length === older.length && older.every((type) => stored.includes(type)));
};

/** The stored types, or the default - try/catch for the same reason
    `readBoardView` does one: localStorage throws in a partitioned or
    locked-down context, and the board still has to render. Restores the
    `CardFilter.types` invariant: in `ISSUE_TYPES` order and types this build
    does not have dropped. A stored empty list is a choice - none - and reads
    back as `[]`; a non-empty list with no type this build knows is not, and
    falls back to the default. Always a fresh array, so nothing holding the
    result can mutate `DEFAULT_TYPES`. A list of exactly the six older types, or the five before them,
    reads as all seven: it was "every type" when it was saved. */
export function readBoardTypes(): IssueType[] {
  try {
    const stored: unknown = JSON.parse(window.localStorage.getItem(BOARD_TYPES_STORAGE_KEY) ?? 'null');
    if (Array.isArray(stored)) {
      if (stored.length === 0) return [];
      if (isEveryOlderType(stored)) return [...DEFAULT_TYPES];
      const known = ISSUE_TYPES.filter((type) => stored.includes(type));
      if (known.length > 0) return known;
    }
  } catch {
    /* See above. */
  }
  return [...DEFAULT_TYPES];
}

/** Persists the choice. A store that cannot be written is not worth
    surfacing: the choice holds until the next reload, as the theme's does. */
export function writeBoardTypes(types: IssueType[]): void {
  try {
    window.localStorage.setItem(BOARD_TYPES_STORAGE_KEY, JSON.stringify(types));
  } catch {
    /* See above. */
  }
}

/** Where the contributions choice is persisted - next to
    BOARD_TYPES_STORAGE_KEY. */
export const BOARD_CONTRIBUTIONS_STORAGE_KEY = 'hatch.board.contributions';

/** The stored choice, or `'all'` - for anything unknown or unreadable, with the
    same try/catch as readBoardTypes and for the same reason. */
export function readBoardContributions(): ContributionChoice {
  try {
    const stored = window.localStorage.getItem(BOARD_CONTRIBUTIONS_STORAGE_KEY);
    const known = CONTRIBUTION_CHOICES.find((choice) => choice === stored);
    if (known) return known;
  } catch {
    /* See above. */
  }
  return 'all';
}

/** Persists the choice, `'all'` included. A store that cannot be written is not
    worth surfacing, as writeBoardTypes already treats its own store. */
export function writeBoardContributions(choice: ContributionChoice): void {
  try {
    window.localStorage.setItem(BOARD_CONTRIBUTIONS_STORAGE_KEY, choice);
  } catch {
    /* See above. */
  }
}

/** Where the chosen project is persisted - namespaced next to
    BOARD_TYPES_STORAGE_KEY. */
export const BOARD_PROJECT_STORAGE_KEY = 'hatch.board.project';

/** The stored project key, or '' when nothing is stored, the stored value
    is not a string, or storage throws - same try/catch as readBoardTypes,
    same reason. '' means "every project", a choice worth remembering, not
    an absence. */
export function readBoardProject(): string {
  try {
    const stored = window.localStorage.getItem(BOARD_PROJECT_STORAGE_KEY);
    if (typeof stored === 'string') return stored;
  } catch {
    /* See above. */
  }
  return '';
}

/** Persists the choice, '' included - All is a choice like any other. A
    store that cannot be written is not worth surfacing, as writeBoardTypes
    already treats its own store. */
export function writeBoardProject(key: string): void {
  try {
    window.localStorage.setItem(BOARD_PROJECT_STORAGE_KEY, key);
  } catch {
    /* See above. */
  }
}

/** Which project a board opens on: a link somebody pasted wins over what
    this browser remembers, since it names a project somebody meant to land
    on; absent or empty, this browser's last choice stands. */
export const initialProject = (fromUrl: string | null): string => fromUrl || readBoardProject();

/** `project` as the picker would actually offer it: itself when `offered`
    names that key, else `''` - including when `offered.length < 2`, since
    the picker is hidden then and a lit filter could never be cleared by
    hand. A scope outside of which `project` falls, or a remembered key for a
    project this browser's scope no longer offers, both read this way. */
export function scrubbedProject(project: string, offered: { key: string }[]): string {
  if (project === '') return '';
  if (offered.length < 2) return '';
  return offered.some((p) => p.key === project) ? project : '';
}

/** The `location.state` key the board leaves its filter under when a press
    takes the person off it (Open in Search), so Back finds the filter as it was.
    History state and not storage: it goes with the entry, and nothing is
    remembered beyond it. */
export const BOARD_FILTER_STATE = 'boardFilter';

/** `state` with the filter set aside under `BOARD_FILTER_STATE` and everything
    else kept. */
export function withBoardFilter(state: unknown, filter: CardFilter): Record<string, unknown> {
  return { ...((state ?? {}) as Record<string, unknown>), [BOARD_FILTER_STATE]: filter };
}

/** The parts of the filter that are local to the page - the box, Needs a
    person, the assignee and Filed by - read back off a history entry's state.
    Each is kept only when it has the shape of its field, so a hand-made or
    older entry reads as the defaults for what it gets wrong. An entry saved
    with the old `waiting` or `blocked` switch on opens with Needs a person on. The types,
    contributions and project are not read here: storage and the address hold
    those. */
export function readBoardFilterState(
  state: unknown,
): Pick<CardFilter, 'query' | 'needsPerson' | 'assignee' | 'category' | 'filedBy'> {
  const saved = (state as Record<string, unknown> | null | undefined)?.[BOARD_FILTER_STATE] as
    | Record<string, unknown>
    | null
    | undefined;
  const from = saved !== null && typeof saved === 'object' ? saved : {};
  const { query, needsPerson: needs, waiting, blocked, assignee, category, filedBy } = from;

  return {
    query: typeof query === 'string' ? query : DEFAULT_FILTER.query,
    needsPerson: needs === true || waiting === true || blocked === true,
    assignee: typeof assignee === 'string' ? assignee : DEFAULT_FILTER.assignee,
    category: typeof category === 'string' && CATEGORIES.some((c) => c.name === category) ? category : DEFAULT_FILTER.category,
    filedBy:
      Array.isArray(filedBy) && filedBy.every((name) => typeof name === 'string')
        ? (filedBy as string[])
        : DEFAULT_FILTER.filedBy,
  };
}

/** Whether this filter is hiding anything, which is what decides if the board
    says so out loud, and if Reset is drawn. */
export const isFiltering = (filter: CardFilter): boolean =>
  filter.types.length < ISSUE_TYPES.length ||
  filter.query.trim() !== '' ||
  filter.needsPerson ||
  filter.assignee !== '' ||
  filter.category !== '' ||
  filter.filedBy !== null ||
  filter.project !== '' ||
  filter.contributions !== 'all';

/**
 * Everything about a card that a search box can see: its key, its title, its
 * type, and the parent it hangs under. Not its description - the board does not
 * carry one (IssueCardDto), and searching text the browser does not have would
 * find nothing while looking like it worked.
 */
const haystack = (card: IssueCard): string =>
  `${card.key} ${card.title} ${card.type} ${card.parentKey ?? ''}`.toLowerCase();

/**
 * Whether a card matches what was typed. Every whitespace-separated term has to
 * appear somewhere, in any order - so "bug cert" finds the certificate bug
 * without anybody having to type the words the way the title has them.
 */
export function matchesQuery(card: IssueCard, query: string): boolean {
  const terms = query.toLowerCase().split(/\s+/).filter(Boolean);
  if (terms.length === 0) return true;

  const text = haystack(card);
  return terms.every((term) => text.includes(term));
}

/**
 * Whether a card belongs to whoever was chosen. Off matches everything;
 * `UNASSIGNED` is the cards with no assignee at all,
 * which includes the ones whose person has been deleted or whose key has been
 * revoked - the server has already resolved those to null, so there is nothing
 * for the browser to know about it.
 */
export const matchesAssignee = (card: IssueCard, assignee: string): boolean => {
  if (assignee === '') return true;
  if (assignee === UNASSIGNED) return card.assignee === null;
  return card.assignee !== null && assigneeToken(card.assignee) === assignee;
};

/** Whether a card is of the category chosen. Off matches everything; a card
    with no category reads as `none`. */
export const matchesCategory = (card: IssueCard, category: string): boolean =>
  category === '' || (card.category ?? 'none') === category;

/** Whether a card was filed by one of the names chosen. `null` matches
    everything; `[]` matches nothing. */
export const matchesFiledBy = (card: IssueCard, filedBy: string[] | null): boolean =>
  filedBy === null || filedBy.includes(card.createdBy);

/** Whether a card is drawn under the contributions choice: *all* draws every
    card, *only* the ones with a record, *hidden* the ones without. */
export const matchesContributions = (card: IssueCard, choice: ContributionChoice): boolean =>
  choice === 'all' || (choice === 'only') === Boolean(card.contribution);

/**
 * Whether a card passes the filter. `stories` is each epic's carried stories
 * (`storiesByEpic` from `carried()`, lib/storiesOnEpics.ts); an epic answers
 * the needs-a-person, assignee, category, filed-by and query clauses for the group of itself and its
 * stories, each clause decided on its own. The types, project and
 * contributions clauses stay the card's own. With no stories the group is the card alone.
 *
 * `rows` is the work queue by issue key. The needs-a-person clause is decided
 * here, so it is tested here: human work and an open question pass without
 * rows, but with the switch on and no rows (the queue still loading, or its
 * read failed) a queue row cannot pass, rather than every card.
 */
export const matchesFilter = (
  card: IssueCard,
  filter: CardFilter,
  stories: Map<string, IssueCard[]> = new Map(),
  rows: ReadonlyMap<string, QueueEntry> | null = null,
): boolean => {
  const group = [card, ...(stories.get(card.key) ?? [])];
  return (
    filter.types.includes(card.type) &&
    (!filter.needsPerson ||
      // Nobody is waited on for a parked ticket, on its own card or a dot on it.
      (!card.parked &&
        group.some(
          (c) =>
            !c.parked &&
            (isReadyHumanWork(c) || c.openQuestions > 0 || (rows !== null && needsPerson(rows.get(c.key), c))),
        ))) &&
    group.some((c) => matchesAssignee(c, filter.assignee)) &&
    group.some((c) => matchesCategory(c, filter.category)) &&
    group.some((c) => matchesFiledBy(c, filter.filedBy)) &&
    (filter.project === '' || card.projectKey === filter.project) &&
    matchesContributions(card, filter.contributions) &&
    group.some((c) => matchesQuery(c, filter.query))
  );
};

/**
 * The cards that pass the filter. A carried story has no card of its own - it
 * is drawn inside its epic's - so its epic answers for it (`stories`): finding
 * the story finds the epic. Carried stories that are in `cards` are not removed
 * here; the page's `carriedKeys` filter stays the one place they leave.
 */
export const filterCards = (
  cards: IssueCard[],
  filter: CardFilter,
  stories: Map<string, IssueCard[]> = new Map(),
  rows: ReadonlyMap<string, QueueEntry> | null = null,
): IssueCard[] => cards.filter((card) => matchesFilter(card, filter, stories, rows));

/**
 * The assignees the board actually has cards for, in picker order and with
 * duplicates collapsed.
 *
 * Derived from the cards rather than fetched, for the reason this whole module
 * gives: the board is already in the browser, and a facet offering somebody
 * with no cards on it is a choice that can only blank the screen. The picker on
 * the issue page is the other question - who *could* own this - and that one is
 * a read.
 */
export function assigneeFacets(cards: IssueCard[]): Assignee[] {
  const seen = new Map<string, Assignee>();
  for (const card of cards) {
    if (card.assignee) seen.set(assigneeToken(card.assignee), card.assignee);
  }

  return [...seen.values()].sort(compareAssignees);
}

/** Who filed the cards on the board, each with how many, sorted
    case-insensitively. Given the whole board and not the visible cards, for the
    reason `assigneeFacets` is: choosing a name must not shrink the list it was
    chosen from. A card with no `createdBy` is skipped - there is no one to
    choose. */
export function filedByFacets(cards: IssueCard[]): { name: string; count: number }[] {
  const counts = new Map<string, number>();
  for (const card of cards) {
    if (card.createdBy) counts.set(card.createdBy, (counts.get(card.createdBy) ?? 0) + 1);
  }

  return [...counts]
    .map(([name, count]) => ({ name, count }))
    .sort((a, b) => a.name.toLowerCase().localeCompare(b.name.toLowerCase()) || a.name.localeCompare(b.name));
}

/** `filedBy` as the board could actually draw it, as `scrubbedProject` does for
    a project: names no card carries any more are dropped, and a list that holds
    every name offered - or that is left with none of its own - reads `null`,
    since a blank board nobody chose has no cause to show. A deliberate `[]`
    stays `[]`, unless nothing is offered at all. In `offered`'s order. */
export function scrubbedFiledBy(filedBy: string[] | null, offered: string[]): string[] | null {
  if (filedBy === null || offered.length === 0) return null;
  if (filedBy.length === 0) return filedBy;

  const kept = offered.filter((name) => filedBy.includes(name));
  return kept.length === 0 || kept.length === offered.length ? null : kept;
}

/** What the Filed by control says: `All`, `None`, the one name chosen, or
    `2 of 5`. */
export function filedBySummary(filedBy: string[] | null, offered: number): string {
  if (filedBy === null) return 'All';
  if (filedBy.length === 0) return 'None';
  if (filedBy.length === 1) return filedBy[0];
  return `${filedBy.length} of ${offered}`;
}

/** Flips the Needs a person switch. */
export const toggleNeedsPerson = (filter: CardFilter): CardFilter => ({
  ...filter,
  needsPerson: !filter.needsPerson,
});

/** Adds or removes one type, which is what a list of checkboxes does to a
    filter. Unticking the only one left gives `types: []`, which draws nothing. */
export function toggleType(filter: CardFilter, type: IssueType): CardFilter {
  return { ...filter, types: toggleChoice(filter.types, type, ISSUE_TYPES) };
}

/** Draws a type if it is not drawn already. Filing an issue of a hidden type
    uses it, so the card is on the board it was filed from. Returns the same
    object when there is nothing to do, so a caller can skip a re-render. */
export const revealType = (filter: CardFilter, type: IssueType): CardFilter =>
  filter.types.includes(type)
    ? filter
    : { ...filter, types: ISSUE_TYPES.filter((t) => t === type || filter.types.includes(t)) };

/** How many cards of each type there are, zero included, so a row can say "0"
    rather than nothing. Given the whole board and not the visible cards, for
    the reason `assigneeFacets` is: choosing a thing must not shrink the list
    you chose it from. */
export function typeCounts(cards: IssueCard[]): Record<IssueType, number> {
  const counts: Record<IssueType, number> = { ambition: 0, epic: 0, reflection: 0, brainstorm: 0, screening: 0, shaping: 0, work: 0, story: 0, task: 0, bug: 0 };
  for (const card of cards) counts[card.type] += 1;
  return counts;
}

const PLURALS: Record<IssueType, string> = {
  ambition: 'ambitions',
  epic: 'epics',
  reflection: 'reflections',
  brainstorm: 'brainstorms',
  screening: 'screenings',
  shaping: 'shapings',
  work: 'work tickets',
  story: 'stories',
  task: 'tasks',
  bug: 'bugs',
};

/** What the Types control says: `None` for an empty choice, `All`,
    `All but tasks` for four, and for one to three the ones drawn
    (`Epics, stories`). */
export function typesSummary(types: IssueType[]): string {
  if (types.length === 0) return 'None';
  if (types.length >= ISSUE_TYPES.length) return 'All';
  if (types.length === ISSUE_TYPES.length - 1) {
    const missing = ISSUE_TYPES.find((type) => !types.includes(type));
    if (missing) return `All but ${PLURALS[missing]}`;
  }

  const listed = ISSUE_TYPES.filter((type) => types.includes(type))
    .map((type) => PLURALS[type])
    .join(', ');
  return listed.charAt(0).toUpperCase() + listed.slice(1);
}
