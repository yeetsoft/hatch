/* The two choices every section of the progress report reads - the period it
   covers and who it is written for - apart from the hook that holds them in
   the address. Nothing here touches React; the browser's store is reached only
   by the two stored-reader functions, and they never throw. */

import { reportPeriod, reportRange, VIEW, type ReportPeriod } from './ambitionReport';
import { SCOPE, scopeSearch } from './scope';

/** The three periods a report can cover: the last two weeks, the last four, or
    each ambition's own span from the day it started. */
export type Covering = '2w' | '4w' | 'start';

/** Who the report is written for. A wording, not a permission: anyone who can
    open the page can read either. */
export type Reader = 'client' | 'team';

/** The URL names the two choices are held under. */
export const COVERING = 'covering';
export const FOR = 'for';

/** Where the reader's choice is remembered - namespaced, as the board's own
    `hatch.board.view` is. */
export const READER_STORAGE_KEY = 'hatch.report.reader';

export const DEFAULT_COVERING: Covering = '2w';
export const DEFAULT_READER: Reader = 'client';

/** The period the address names. Two weeks is the default and is what any
    value this page does not know reads as. */
export function readCovering(params: URLSearchParams): Covering {
  const value = params.get(COVERING);

  return value === '4w' || value === 'start' ? value : DEFAULT_COVERING;
}

/** A copy of `params` naming `covering`: no `covering` at all for two weeks,
    which is the default and so writes nothing. Every other param is kept; the
    input is never mutated. */
export function withCovering(params: URLSearchParams, covering: Covering): URLSearchParams {
  const next = new URLSearchParams(params);

  if (covering === DEFAULT_COVERING) next.delete(COVERING);
  else next.set(COVERING, covering);

  return next;
}

const isReader = (value: unknown): value is Reader => value === 'client' || value === 'team';

/** Who the report is written for: the address's `for` where it names one, else
    what this browser remembers (`stored`), else Client. A `for` this page does
    not know reads the same as none. */
export function readReader(params: URLSearchParams, stored: Reader | null): Reader {
  const value = params.get(FOR);

  if (isReader(value)) return value;

  return stored ?? DEFAULT_READER;
}

/** A copy of `params` naming `reader`. Always written, Client too: a link has
    to open the same report whatever the other browser remembers. */
export function withReader(params: URLSearchParams, reader: Reader): URLSearchParams {
  const next = new URLSearchParams(params);
  next.set(FOR, reader);

  return next;
}

/** The remembered reader, or none - for a store that is empty, holds some other
    word, or throws, as it does in a partitioned or locked-down context. */
export function readStoredReader(): Reader | null {
  try {
    const value = window.localStorage.getItem(READER_STORAGE_KEY);

    return isReader(value) ? value : null;
  } catch {
    return null;
  }
}

/** Remembers the choice. A store that cannot be written is not worth
    surfacing: the choice still holds in the address. */
export function writeStoredReader(reader: Reader): void {
  try {
    window.localStorage.setItem(READER_STORAGE_KEY, reader);
  } catch {
    /* See above. */
  }
}

/** The days a choice covers, both ends at the reader's own midnight. `to` is
    today. `from` is null for "since each ambition started": each ambition has
    its own start, so there is no one day to name. The two- and four-week
    periods are today and the 13, or 27, days before it. */
export function coveringPeriod(now: Date, covering: Covering): { from: Date | null; to: Date } {
  const [year, month, day] = [now.getFullYear(), now.getMonth(), now.getDate()];
  const to = new Date(year, month, day);

  if (covering === 'start') return { from: null, to };
  if (covering === '2w') return reportPeriod(now);

  return { from: new Date(year, month, day - 27), to };
}

/** What a section says after "what changed": "in these two weeks". */
export function coveringWords(covering: Covering): string {
  if (covering === '4w') return 'in these four weeks';
  if (covering === 'start') return 'since each ambition started';

  return 'in these two weeks';
}

/** The masthead's period line: "Covering 16 – 29 November 2026", or where there
    is no one start, "Covering each ambition since it started". */
export function coveringMasthead(now: Date, covering: Covering): string {
  const { from, to } = coveringPeriod(now, covering);

  if (from === null) return 'Covering each ambition since it started';

  const period: ReportPeriod = { from, to };

  return `Covering ${reportRange(period)}`;
}

/** The address that opens this report for anyone: `base` (an origin and a path)
    with `view=report`, `covering`, `for` and the scope all written out - the
    defaults too - so what the other browser remembers does not change it. Every
    other param of `params` is kept; the input is never mutated. */
export function reportLink(
  base: string,
  params: URLSearchParams,
  covering: Covering,
  reader: Reader,
  scopeKeys: string[],
): string {
  const next = new URLSearchParams(params);
  next.set(VIEW, 'report');
  next.set(COVERING, covering);
  next.set(FOR, reader);

  if (scopeKeys.length > 0) next.set(SCOPE, scopeKeys.join(','));
  else next.delete(SCOPE);

  return `${base}${scopeSearch(next)}`;
}
