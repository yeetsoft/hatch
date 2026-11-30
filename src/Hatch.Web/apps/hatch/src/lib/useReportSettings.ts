import { useMemo } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import {
  coveringPeriod,
  coveringRange,
  coveringWords,
  periodName,
  readCovering,
  readDates,
  readReader,
  readStoredReader,
  withCovering,
  withReader,
  writeStoredReader,
  type Covering,
  type Reader,
} from './reportSettings';
import { scopeSearch } from './scope';

/**
 * The period a report covers and who it is written for, and the presses that
 * change them: the one place every section of the report reads them from, so
 * none of them reads the address itself.
 *
 * `period` is the days it covers (`from` is null for "since each ambition
 * started", which has no one start), `covering` says which choice it is - the
 * fourth, `dates`, only where the address names two instants - `dates` holds
 * those instants and `datesName` the period as that choice is labelled, `range`
 * is what the read is asked with, `words` is how a section says it ("in these
 * two weeks"), and `reader` is Client or Team.
 *
 * A press replaces the address and adds no history entry, so one Back still
 * leaves Report mode. The search is written by `scopeSearch`, so the scope
 * keeps its commas. Pressing a reader also remembers it in this browser, and
 * that is read only where the address names none.
 */
export function useReportSettings() {
  const [params] = useSearchParams();
  const { pathname } = useLocation();
  const navigate = useNavigate();

  const covering = readCovering(params);
  const reader = readReader(params, readStoredReader());

  /* Keyed on the address's own text rather than on `params`, which is a fresh
     object every render: `now` stays fixed for as long as the address does, so
     a period does not drift under a section that fetches by it. */
  const search = params.toString();
  // eslint-disable-next-line react-hooks/exhaustive-deps -- `search` is the key; `now` is read inside
  const now = useMemo(() => new Date(), [search]);
  // eslint-disable-next-line react-hooks/exhaustive-deps -- `search` is the key; the dates are read inside
  const dates = useMemo(() => readDates(params), [search]);

  const period = useMemo(() => coveringPeriod(now, covering, dates), [now, covering, dates]);
  const range = useMemo(() => coveringRange(period, covering, dates), [period, covering, dates]);
  const datesName = covering === 'dates' && period.from !== null ? periodName({ from: period.from, to: period.to }, now) : null;

  /* A press that would write the address it already has writes nothing. */
  const write = (next: URLSearchParams) => {
    const target = scopeSearch(next);
    if (target === scopeSearch(params)) return;
    navigate({ pathname, search: target }, { replace: true });
  };

  const setCovering = (next: Covering) => write(withCovering(params, next));

  const setReader = (next: Reader) => {
    /* Remembered even where the address already says so: a link that named
       Team and was then pressed to Team is still the reader's own choice. */
    writeStoredReader(next);
    write(withReader(params, next));
  };

  return { now, covering, reader, period, range, dates, datesName, words: coveringWords(period), setCovering, setReader };
}

export type ReportSettings = ReturnType<typeof useReportSettings>;
