/* How the Steer list is narrowed and ordered, and how the address says it. The words the server takes are
   ReadinessAreaRows'. Nothing here touches React or the DOM. */

import type { ReadinessAreaRow } from '../types';

export type SteerFilter =
  | 'waiting-on-person'
  | 'climbing'
  | 'waiting-to-climb'
  | 'at-rest'
  | 'has-proposal'
  | 'started-by-agent'
  | 'much-used-at-rest';

/** The narrowings, in the order the bar draws them, the address writes them and the words say them. */
export const FILTERS: readonly { value: SteerFilter; label: string }[] = [
  { value: 'waiting-on-person', label: 'Waiting on me' },
  { value: 'climbing', label: 'Climbing' },
  { value: 'waiting-to-climb', label: 'Waiting to climb' },
  { value: 'at-rest', label: 'At rest' },
  { value: 'has-proposal', label: 'Proposals' },
  { value: 'started-by-agent', label: 'Started by agents' },
  { value: 'much-used-at-rest', label: 'Much used at rest' },
];

export type SteerOrder = 'name' | 'level' | 'goal' | 'cost' | 'moved';

/** The orderings; the first is the default. */
export const ORDERS: readonly { value: SteerOrder; label: string }[] = [
  { value: 'name', label: 'Name' },
  { value: 'level', label: 'Level' },
  { value: 'goal', label: 'Goal' },
  { value: 'cost', label: 'Cost' },
  { value: 'moved', label: 'Last moved' },
];

export interface SteerView {
  filters: SteerFilter[];
  /** The number that counts as use. Empty where Much used at rest is off, or no number is chosen yet. */
  used: string;
  search: string;
  order: SteerOrder;
  desc: boolean;
}

/** The plain list: nothing narrowed, in the tree's order. */
export const PLAIN_VIEW: SteerView = { filters: [], used: '', search: '', order: 'name', desc: false };

const VIEW_KEYS = ['filter', 'used', 'search', 'order', 'desc'] as const;
const PAGES = 'pages';
const MUCH_USED: SteerFilter = 'much-used-at-rest';

/** The most pages a link reads. */
export const MOST_PAGES = 25;

export const NO_USE_WORDS = 'No area holds a number, so nothing counts as use.';

/** The known words among `words`, each once, in the bar's order. */
function knownFilters(words: readonly string[]): SteerFilter[] {
  const given = new Set(words.map((w) => w.trim().toLowerCase()));
  return FILTERS.map((f) => f.value).filter((value) => given.has(value));
}

export function readView(params: URLSearchParams): SteerView {
  const filters = knownFilters(params.getAll('filter'));
  const word = params.get('order')?.toLowerCase();

  return {
    filters,
    used: filters.includes(MUCH_USED) ? (params.get('used') ?? '').trim() : '',
    search: (params.get('search') ?? '').trim(),
    order: ORDERS.find((o) => o.value === word)?.value ?? 'name',
    desc: params.get('desc')?.toLowerCase() === 'true',
  };
}

/** A copy of `params` naming `view` and `pages`, with every default left out and every other key kept. */
export function writeView(params: URLSearchParams, view: SteerView, pages: number): URLSearchParams {
  const next = new URLSearchParams(params);
  for (const key of [...VIEW_KEYS, PAGES]) next.delete(key);

  for (const filter of knownFilters(view.filters)) next.append('filter', filter);
  if (view.filters.includes(MUCH_USED) && view.used.trim()) next.set('used', view.used.trim());
  if (view.search.trim()) next.set('search', view.search.trim());
  if (view.order !== 'name') next.set('order', view.order);
  /* The read binds a boolean, so it refuses `desc=1`. */
  if (view.desc) next.set('desc', 'true');
  if (pages > 1) next.set(PAGES, String(Math.min(pages, MOST_PAGES)));

  return next;
}

/** The view alone, as the read is asked for it and as a saved view holds it. */
export const viewQuery = (view: SteerView): string => writeView(new URLSearchParams(), view, 1).toString();

/** Whether the address says anything about the list. */
export const namesSteer = (params: URLSearchParams): boolean => [...VIEW_KEYS, PAGES].some((key) => params.has(key));

export function toggleFilter(view: SteerView, filter: SteerFilter): SteerView {
  const filters = view.filters.includes(filter)
    ? view.filters.filter((f) => f !== filter)
    : knownFilters([...view.filters, filter]);

  return { ...view, filters, used: filters.includes(MUCH_USED) ? view.used : '' };
}

/** `view` with nothing narrowed, in the order it had. */
export const clearNarrowing = (view: SteerView): SteerView => ({ ...view, filters: [], used: '', search: '' });

export const narrowed = (view: SteerView): boolean => view.filters.length > 0 || view.search.trim() !== '';

/** Whether two views read the same list. */
export function sameView(a: SteerView, b: SteerView): boolean {
  return viewQuery(a).toLowerCase() === viewQuery(b).toLowerCase();
}

/** The narrowing in words: `Waiting on me, Climbing, search "pager"`. Empty where nothing is narrowed. */
export function viewWords(view: SteerView): string {
  const words = FILTERS.filter((f) => view.filters.includes(f.value)).map((f) => f.label);
  if (view.search.trim()) words.push(`search "${view.search.trim()}"`);
  return words.join(', ');
}

/** What a narrowing that matched no area says, with `proposals` waiting in the scope. */
export function emptyWords(view: SteerView, proposals: number): string {
  if (view.filters.includes('has-proposal') && proposals > 0) {
    const waiting = proposals === 1 ? '1 proposal is' : `${proposals.toLocaleString('en-GB')} proposals are`;
    return `No area matches. ${waiting} waiting.`;
  }

  return `No area matches ${viewWords(view)}.`;
}

/** Whether the read cannot be asked yet: it refuses Much used at rest with no number named. */
export const needsUsed = (view: SteerView): boolean => view.filters.includes(MUCH_USED) && !view.used.trim();

type Numbered = Pick<ReadinessAreaRow, 'numbers'>;

/** The number name most rows hold, ties going to the first by alphabet; null where no row holds one. */
export function usedDefault(rows: readonly Numbered[]): string | null {
  const held = new Map<string, number>();
  for (const row of rows) {
    for (const name of new Set((row.numbers ?? []).map((n) => n.name))) held.set(name, (held.get(name) ?? 0) + 1);
  }

  const [first] = [...held].sort(([a, x], [b, y]) => y - x || a.localeCompare(b));
  return first?.[0] ?? null;
}

/** `seen` with the number names on `rows`, by alphabet. `seen` itself where the rows name nothing new. */
export function usedNames(rows: readonly Numbered[], seen: string[]): string[] {
  const names = new Set(seen);
  for (const row of rows) for (const n of row.numbers ?? []) names.add(n.name);

  return names.size === seen.length ? seen : [...names].sort((a, b) => a.localeCompare(b));
}

/** How many pages the address asks to have read: 1 to {@link MOST_PAGES}. */
export function pagesWanted(params: URLSearchParams): number {
  const pages = Number(params.get(PAGES) ?? 1);
  return Number.isInteger(pages) && pages > 1 ? Math.min(pages, MOST_PAGES) : 1;
}

/** Whether the rows are drawn as a tree: only the tree's own order, whole, has each row under the one above it. */
export const treeShown = (view: SteerView): boolean => view.order === 'name' && !view.desc && !narrowed(view);

/** Whether each project's rows are headed, where several are shown: only the name order keeps them together. */
export const headsShown = (view: SteerView): boolean => view.order === 'name';
