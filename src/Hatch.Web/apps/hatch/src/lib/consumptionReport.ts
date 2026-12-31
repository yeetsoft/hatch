/* The consumption report's own arithmetic: what the URL says about type,
   status and sort, how a run of milliseconds reads, what a row's dollars say,
   and every sentence the page speaks. Nothing here touches React or the DOM,
   so what can be wrong lives in a function with a test beside it.

   The window is lib/reportWindow.ts's and the project filter is lib/timeline.ts's
   (`PROJECT`, `reportProjects`, `withProjects`); the page imports each from
   there and nothing here copies either. */

import type { ConsumptionReport, ConsumptionSort, IssueType, WorkLogTotals } from '../types';
import { ISSUE_TYPES } from '../types';
import type { Category } from './category';
import { DEFAULT_MEASURE, MEASURE, dayLabel, parseMeasure, type SpendMeasure } from './leaderboard';
import { UNPRICED_TITLE, moneyPhrase, totalsPhrase } from './workLog';

/** How many rows the table asks for. The endpoint takes up to 500 and defaults
    to the same hundred; it is sent anyway so the page's cap is its own. */
export const TABLE_LIMIT = 100;

export const TYPE = 'type';
export const STATUS = 'status';
export const SORT = 'sort';

export type ConsumptionType = IssueType | 'all';

export const DEFAULT_TYPE: ConsumptionType = 'epic';
export const DEFAULT_SORT: ConsumptionSort = 'activity';

const TYPES: ConsumptionType[] = [...ISSUE_TYPES, 'all'];
const SORTS: ConsumptionSort[] = ['activity', 'tokens', 'cost', 'time'];

/** The type the URL names, or `epic`: trimmed and lower-cased first, and
    anything that is not one of the six types or `all` is a typo, not an error. */
export function resolveType(params: URLSearchParams): ConsumptionType {
  const raw = params.get(TYPE)?.trim().toLowerCase();

  return TYPES.find((type) => type === raw) ?? DEFAULT_TYPE;
}

/** A copy of `params` with the type set, or removed at `epic` - the default is
    not written to the URL. Every other param is kept; the input is never
    mutated. */
export function withType(params: URLSearchParams, type: ConsumptionType): URLSearchParams {
  const next = new URLSearchParams(params);
  if (type === DEFAULT_TYPE) next.delete(TYPE);
  else next.set(TYPE, type);

  return next;
}

/** The sort the URL names, or `activity`. */
export function resolveSort(params: URLSearchParams): ConsumptionSort {
  const raw = params.get(SORT)?.trim().toLowerCase();

  return SORTS.find((sort) => sort === raw) ?? DEFAULT_SORT;
}

/** A copy of `params` with the sort set, or removed at `activity`. */
export function withSort(params: URLSearchParams, sort: ConsumptionSort): URLSearchParams {
  const next = new URLSearchParams(params);
  if (sort === DEFAULT_SORT) next.delete(SORT);
  else next.set(SORT, sort);

  return next;
}

/** The measure the URL names, or `tokens`: the graph's own, which the leaderboard
    reads the same way. */
export const resolveMeasure = (params: URLSearchParams): SpendMeasure => parseMeasure(params.get(MEASURE));

/** A copy of `params` with the measure set, or removed at `tokens`. */
export function withMeasure(params: URLSearchParams, measure: SpendMeasure): URLSearchParams {
  const next = new URLSearchParams(params);
  if (measure === DEFAULT_MEASURE) next.delete(MEASURE);
  else next.set(MEASURE, measure);

  return next;
}

/** The query string the report's *read* depends on: every param but `measure`,
    which only rescales a graph that is already drawn. Keying the load on this
    rather than on the whole string is what lets the toggle skip the refetch. */
export function readSearch(params: URLSearchParams): string {
  const next = new URLSearchParams(params);
  next.delete(MEASURE);

  return next.toString();
}

/** The filter the report's JSON read and its CSV download share - every
    param `getConsumptionReport` sends but `limit`, which the download has
    no cap to carry. */
export interface ConsumptionFilterQuery {
  from?: string | null;
  to?: string | null;
  type?: ConsumptionType | null;
  /** Counts only work on tickets of this category; unset or empty counts all. */
  category?: Category | null;
  sort?: ConsumptionSort | null;
  offsetMinutes: number;
  statusId?: number[] | null;
  projectId?: number[] | null;
}

/** `query` as the server takes it: `projectId` and `statusId` repeated once
    per id, `type` and `sort` left off at their default, `offsetMinutes`
    always sent. The one function `getConsumptionReport` and the CSV link
    both build their query string from. */
export function consumptionFilterQuery(query: ConsumptionFilterQuery): URLSearchParams {
  const params = new URLSearchParams();
  if (query.from) params.set('from', query.from);
  if (query.to) params.set('to', query.to);
  for (const id of query.projectId ?? []) params.append('projectId', String(id));
  for (const id of query.statusId ?? []) params.append('statusId', String(id));
  if (query.type) params.set('type', query.type);
  if (query.category) params.set('category', query.category);
  if (query.sort) params.set('sort', query.sort);
  params.set('offsetMinutes', String(query.offsetMinutes));
  return params;
}

/** What a chosen category narrows the count to, as a sentence for under the
    title - a row's figure is smaller than its ticket's own page shows, and this
    says why. Empty where no category is chosen. */
export function describeCategory(category: Category | null | undefined): string {
  switch (category) {
    case 'bug':
      return 'Only work on bug fixes is counted.';
    case 'feature':
      return 'Only work on features is counted.';
    case 'none':
      return 'Only work on tickets with no category is counted.';
    default:
      return '';
  }
}

/** The CSV route's address for the same filter the JSON read used, uncapped -
    a plain link, not a fetch, so the browser's own download handling and the
    server's `Content-Disposition` name the file. */
export const consumptionCsvHref = (query: ConsumptionFilterQuery): string =>
  `/api/reports/consumption.csv?${consumptionFilterQuery(query).toString()}`;

/** The column the URL names, by its numeric id, or null for every column. A
    column has no `key` the way a project does, and the id is what the API takes.
    Anything that is not a positive whole number is no column at all. */
export function resolveStatusId(params: URLSearchParams): number | null {
  const raw = params.get(STATUS)?.trim();
  if (!raw || !/^\d+$/.test(raw)) return null;

  const id = Number(raw);

  return Number.isSafeInteger(id) && id > 0 ? id : null;
}

/** A copy of `params` with the column set, or removed for `null` - every column
    is the default. */
export function withStatusId(params: URLSearchParams, id: number | null): URLSearchParams {
  const next = new URLSearchParams(params);
  if (id === null) next.delete(STATUS);
  else next.set(STATUS, String(id));

  return next;
}

const pad = (n: number): string => (n < 10 ? `0${n}` : `${n}`);

/**
 * How long the runners ran, said for a table cell: `48s`, `5m 03s`, `3h 12m`.
 *
 * `workLog.ts`'s `durationPhrase` says the same three shapes without the space,
 * as the terminal's clock does, and the Leaderboard keeps it; a report's column
 * of them reads better with one.
 */
export function humanDuration(ms: number): string {
  if (!Number.isFinite(ms) || ms <= 0) return '0s';

  const seconds = Math.floor(ms / 1_000);
  if (seconds < 60) return `${seconds}s`;

  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ${pad(seconds % 60)}s`;

  return `${Math.floor(minutes / 60)}h ${pad(minutes % 60)}m`;
}

/** What a row's dollars say: a dash with the leaderboard's title when no session
    of it was priced - never `$0`, which would be a price - the sum when all were,
    and the floor with the count beside it when some were not. */
export function rowCost(totals: WorkLogTotals): { text: string; title?: string } {
  if (totals.unpricedSessions >= totals.sessions) return { text: '—', title: UNPRICED_TITLE };

  const sum = moneyPhrase(totals.costUsd);
  if (totals.unpricedSessions === 0) return { text: sum };

  return { text: `${sum} (${totals.unpricedSessions} unpriced)` };
}

/** The line over the table, for every issue that matched and not only the rows
    drawn: `12 issues · 31 sessions · 1.4M tokens · $3.41 · 3h 12m`. */
export const totalsLine = (report: ConsumptionReport): string =>
  `${report.matched} issues · ${totalsPhrase(report.totals)} · ${humanDuration(report.totals.durationMs)}`;

/** The note above the table when it draws fewer rows than matched, or null when
    it draws them all - so a total larger than the rows reads as a cap rather
    than as an error. */
export function capWords(matched: number, shown: number): string | null {
  if (matched <= shown) return null;

  return `The first ${shown} of ${matched} issues. The totals cover all ${matched}.`;
}

/**
 * Which of the two empty states is true, or null when neither is - the
 * leaderboard's own distinction, told apart by `firstSessionAt` (which ignores
 * the window) rather than by a row count. `never` wins when both could speak.
 */
export function emptiness(
  report: ConsumptionReport,
  locale?: string,
): { kind: 'never' | 'range'; text: string } | null {
  if (report.firstSessionAt === null) {
    return { kind: 'never', text: 'Nothing has ever been logged under this filter.' };
  }

  if (report.totals.sessions > 0) return null;

  const last = report.lastSessionAt ?? report.firstSessionAt;

  return {
    kind: 'range',
    text:
      'No issue consumed anything in this window. ' +
      `The log runs from ${dayLabel(report.firstSessionAt, locale)} to ${dayLabel(last, locale)}.`,
  };
}
