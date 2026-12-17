/* The Search page's data layer, apart from the page for the reason every
   other lib file here is: the web test run has no DOM, so what can be wrong
   lives in a function with a test beside it.

   It reads `SearchMatch` from ../types and copies none of it. */

import { ISSUE_TYPES, type SearchHit, type SearchMatch } from '../types';
import { MAX_BULK } from './bulk';

/** The filter the Search page's controls hold. Every field is a string,
    `''` meaning unset - what a `<select>` and an `<input type="date">` hold.
    Field names are the query parameters' own (SearchController.cs:58-67).
    `mode` is `''` for Auto, as every other unset field is, rather than
    `'auto'` - the route's own default spelling. */
export interface SearchFilters {
  q: string;
  projectId: string;
  type: string;
  statusId: string;
  createdFrom: string;
  createdTo: string;
  closedFrom: string;
  closedTo: string;
  mode: '' | 'text' | 'hql';
}

export const EMPTY_SEARCH: SearchFilters = {
  q: '',
  projectId: '',
  type: '',
  statusId: '',
  createdFrom: '',
  createdTo: '',
  closedFrom: '',
  closedTo: '',
  mode: '',
};

/** The control's three choices, in the order they are drawn. */
export const SEARCH_MODES: { value: SearchFilters['mode']; label: string }[] = [
  { value: '', label: 'Auto' },
  { value: 'text', label: 'Text' },
  { value: 'hql', label: 'HQL' },
];

/** The reading line under the box, from the answer's `readAs` - null draws
    nothing, which is what a blank box answers. */
export function readingLine(readAs: 'hql' | 'text' | null): string | null {
  if (readAs === null) return null;
  return readAs === 'hql' ? 'Read as HQL.' : 'Read as words.';
}

const POSITIVE_INTEGER = /^[1-9]\d*$/;
const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;

const idOrEmpty = (raw: string | null): string => (raw !== null && POSITIVE_INTEGER.test(raw) ? raw : '');
const dateOrEmpty = (raw: string | null): string => (raw !== null && ISO_DATE.test(raw) ? raw : '');

/** The filter, off the URL. It never refuses: anything that does not read as
    its field's shape - a `projectId` with a sign or a leading zero, a `type`
    outside `ISSUE_TYPES`, a date not exactly `YYYY-MM-DD` - reads as `''`, so
    a hand-edited link never produces a 400. `q` is kept as typed, not
    trimmed. */
export function readSearch(params: URLSearchParams): SearchFilters {
  const type = params.get('type');
  const mode = params.get('mode');

  return {
    q: params.get('q') ?? '',
    projectId: idOrEmpty(params.get('projectId')),
    type: type !== null && ISSUE_TYPES.includes(type as (typeof ISSUE_TYPES)[number]) ? type : '',
    statusId: idOrEmpty(params.get('statusId')),
    createdFrom: dateOrEmpty(params.get('createdFrom')),
    createdTo: dateOrEmpty(params.get('createdTo')),
    closedFrom: dateOrEmpty(params.get('closedFrom')),
    closedTo: dateOrEmpty(params.get('closedTo')),
    mode: mode === 'text' || mode === 'hql' ? mode : '',
  };
}

/** The fixed order every written query string holds its fields in, so equal
    searches are equal links. */
const FIELD_ORDER: (keyof SearchFilters)[] = [
  'q',
  'projectId',
  'type',
  'statusId',
  'createdFrom',
  'createdTo',
  'closedFrom',
  'closedTo',
  'mode',
];

/** The filter, onto a URL. Only non-empty fields are written, in
    `FIELD_ORDER`; `q` is trimmed and omitted when it trims to nothing. */
export function writeSearch(filters: SearchFilters): URLSearchParams {
  const params = new URLSearchParams();

  for (const field of FIELD_ORDER) {
    const value = field === 'q' ? filters.q.trim() : filters[field];
    if (value) params.set(field, value);
  }

  return params;
}

/** How many hits a page holds. */
export const SEARCH_PAGE = 50;

/** The most hits one request holds - mirrors `SearchController.MaxLimit`. */
export const SEARCH_ROUTE_MAX = 200;

/** The request `getSearch` takes: `writeSearch(filters)` plus `limit` (a page
    unless one is given), plus
    `offset` when it is not the first page. With no project chosen, one
    `projectId` per id in `scopeIds` is appended, so a scoped tab searches only
    its projects; a chosen project is sent alone, and `scopeIds` is not
    consulted. */
export function searchRequest(
  filters: SearchFilters,
  offset: number,
  scopeIds: number[] = [],
  limit: number = SEARCH_PAGE,
): URLSearchParams {
  const params = writeSearch(filters);
  if (filters.projectId === '') {
    for (const id of scopeIds) params.append('projectId', String(id));
  }
  params.set('limit', String(limit));
  if (offset !== 0) params.set('offset', String(offset));

  return params;
}

/** The CSV route's address for the same search: `searchRequest` less `limit` and `offset`. A plain link, so the browser and the server's own file name do the download. */
export const searchCsvHref = (filters: SearchFilters, scopeIds: number[] = []): string => {
  const params = searchRequest(filters, 0, scopeIds);
  params.delete('limit');
  params.delete('offset');
  return `/api/search.csv?${params}`;
};

/** The page's `bulk` switch, off the URL. It is not a filter: it is not in
    `SearchFilters`, so `isSearching`, `searchRequest` and the page's reload key
    never see it. Only the exact value `1` turns it on. */
export function readBulk(params: URLSearchParams): boolean {
  return params.get('bulk') === '1';
}

/** A part of the board's filter that did not travel to Search: carried in the
    link as one `left` each (lib/boardSearch.ts writes them). */
export type LeftValue = 'needs-me' | 'contributions' | 'blocked';

const LEFT_VALUES: LeftValue[] = ['needs-me', 'contributions', 'blocked'];

/** What the board calls each, and why Search cannot ask it: one table, so the
    link's tooltip and the reading line say the same words. */
const LEFT_WORDS: Record<LeftValue, { name: string; reason: string }> = {
  'needs-me': { name: 'Needs me', reason: 'that yet' },
  contributions: { name: 'Contributions', reason: 'that yet' },
  blocked: { name: 'Blocked', reason: 'the work queue' },
};

/** The `left` values off the URL: unknown ones dropped, repeats kept once, in
    the order written. Like `bulk`, not a filter: `writeSearch` does not write
    it, so the first change of the search drops it. */
export function readLeft(params: URLSearchParams): LeftValue[] {
  const read = params.getAll('left').filter((v): v is LeftValue => LEFT_VALUES.includes(v as LeftValue));
  return [...new Set(read)];
}

/** Whether the search arrived from the board's Open in Search. */
export function readFromBoard(params: URLSearchParams): boolean {
  return params.get('from') === 'board';
}

/** `left`, grouped by the reason Search cannot ask it, in the order first met. */
function behindGroups(left: LeftValue[]): { names: string[]; reason: string }[] {
  const groups: { names: string[]; reason: string }[] = [];
  for (const value of left) {
    const { name, reason } = LEFT_WORDS[value];
    const group = groups.find((g) => g.reason === reason);
    if (group) group.names.push(name);
    else groups.push({ names: [name], reason });
  }
  return groups;
}

/** The reading line's sentence for a search that came from the board, and what
    stayed behind. */
export function carriedLine(left: LeftValue[]): string {
  const behind = behindGroups(left).map(
    (g) => `${g.names.join(' and ')} stayed behind, since Search cannot ask ${g.reason}`,
  );
  return behind.length === 0 ? 'Carried from the board.' : `Carried from the board; ${behind.join('; ')}.`;
}

/** The Open in Search button's tooltip: what it does, and what it will leave. */
export function behindTooltip(left: LeftValue[]): string {
  const behind = behindGroups(left).map(
    (g) => `${g.names.join(' and ')} ${g.names.length > 1 ? 'stay' : 'stays'} behind: Search cannot ask ${g.reason}.`,
  );
  return ['Open these in Search.', ...behind].join(' ');
}

/** `params` with `bulk` set as asked, written last so the filters' own order
    holds. A new object: `params` is not touched. */
export function withBulk(params: URLSearchParams, on: boolean): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete('bulk');
  if (on) next.set('bulk', '1');
  return next;
}

/** Where the old Bulk edit address leads: Search with bulk edit on, and the
    old address's own `scope`, if it had one. Nothing else is carried. */
export function bulkRedirectPath(oldSearch: string): string {
  const scope = new URLSearchParams(oldSearch).get('scope');
  const params = new URLSearchParams();
  if (scope) params.set('scope', scope);
  params.set('bulk', '1');
  return `/search?${params}`;
}

/** The requests that bring `loaded` hits up to every match, or to `cap` where
    there are more: `{offset, limit}` pairs, each at most one route's worth.
    Empty when there is nothing more to load. */
export function loadAllPages(
  loaded: number,
  total: number,
  cap: number = MAX_BULK,
): { offset: number; limit: number }[] {
  const want = Math.min(total, cap);
  const pages: { offset: number; limit: number }[] = [];
  for (let offset = loaded; offset < want; offset += SEARCH_ROUTE_MAX) {
    pages.push({ offset, limit: Math.min(SEARCH_ROUTE_MAX, want - offset) });
  }
  return pages;
}

/** `projectId` as the Project facet would actually offer it: itself when
    `offered` names that id, else `''` - including when `offered.length < 2`,
    since the facet is hidden then and a lit filter could never be cleared by
    hand. The id-keyed twin of `scrubbedProject`. */
export function scrubbedProjectId(projectId: string, offered: { id: number }[]): string {
  if (projectId === '') return '';
  if (offered.length < 2) return '';
  return offered.some((p) => String(p.id) === projectId) ? projectId : '';
}

/** Whether any field is set - `q` counting only when it trims to something -
    so the Reset button's condition is exactly "`writeSearch` would write
    something". */
export function isSearching(filters: SearchFilters): boolean {
  return writeSearch(filters).size > 0;
}

/** The results line: `"3 of 340"`, or `"0 results"` when nothing matched. */
export function countLine(shown: number, total: number): string {
  return total === 0 ? '0 results' : `${shown} of ${total}`;
}

/** The results line with the ticks counted: `"50 of 340 · 3 ticked"`. */
export function tickedLine(shown: number, total: number, ticked: number): string {
  return `${countLine(shown, total)} · ${ticked} ticked`;
}

/** What the table head's tick shows: nothing ticked, some, or every loaded hit. A click on
    `clear` or `mixed` ticks every loaded hit; on `all` it clears them. */
export function headTick(loaded: number, ticked: number): 'clear' | 'mixed' | 'all' {
  if (ticked <= 0) return 'clear';
  return ticked >= loaded ? 'all' : 'mixed';
}

/** Whether a next page exists. */
export function hasMore(shown: number, total: number): boolean {
  return shown < total;
}

/** The words a `SearchMatch` reads as, where it differs from its own spelling. */
const MATCH_WORDS: Partial<Record<SearchMatch, string>> = {
  'work-log': 'work log',
  'previous-title': 'previous title',
};

/** The matched cell's words: the server's flags, joined, worded by
    `MATCH_WORDS`. `''` for no words typed, which is what an empty `matched`
    list means. */
export function matchedWords(matched: SearchMatch[]): string {
  return matched.map((m) => MATCH_WORDS[m] ?? m).join(', ');
}

/** The label the previous-titles list opens with, so the wording lives here
    with its tests. */
export const PREVIOUS_TITLES_LABEL = 'Previously';

/** The previous titles a hit's row should show: `hit.previousTitles`, newest
    first as the server sent them, when the hit was found by one of them -
    `[]` otherwise, including when the issue was retitled but matched on its
    current title alone, and when `matched` is empty because nothing was
    typed. */
export function previousTitlesShown(hit: Pick<SearchHit, 'matched' | 'previousTitles'>): string[] {
  return hit.matched.includes('previous-title') ? hit.previousTitles : [];
}

/** The Done column head's link to the issues closed in it - the URL grammar
    for a column's own search, lived in one place. */
export function statusPath(statusId: number): string {
  return `/search?statusId=${statusId}`;
}

/** The OmniBar's trailing row's link to the Search page, for a typed prompt -
    `null` for a blank prompt, which is what leaves the row off. */
export function searchPath(query: string): string | null {
  const trimmed = query.trim();
  if (!trimmed) return null;

  return `/search?${new URLSearchParams({ q: trimmed })}`;
}
