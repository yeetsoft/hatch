import { useEffect, useState } from 'react';
import { keep } from '../keep';
import type { ListReport, ReportResult } from '../keep/report';
import { periodBefore, queryOf, type Period, type Reader } from './reportPeriod';
import { useSignal } from './useSignal';
import { useStanding } from './useStanding';

export type ReportState =
  | { kind: 'loading' }
  /** `before` is the week or month before's report, where there is one and it was read. */
  | { kind: 'ready'; report: ListReport; before: ListReport | null }
  | { kind: 'no-signal' }
  | { kind: 'missing' }
  | { kind: 'signed-out' }
  | { kind: 'failed' };

const LOADING: ReportState = { kind: 'loading' };

/**
 * What a read leaves on screen, given what is there for the same period. A report
 * already drawn stays through a read that brings none back, unless the list is no
 * longer the person's. The period before failing only drops its comparison.
 */
export function settle(held: ReportState, read: ReportResult, before: ReportResult | null): ReportState {
  if (read.kind === 'ok') {
    const was = before?.kind === 'ok' ? before.report : held.kind === 'ready' ? held.before : null;
    return { kind: 'ready', report: read.report, before: was };
  }
  if (read.kind === 'missing') return { kind: 'missing' };
  return held.kind === 'ready' ? held : { kind: read.kind };
}

/**
 * A list's report for a period, read from Hatch: when the period changes, when
 * the signal comes or goes, and when `retry` is asked. Written for the client, it
 * is a different read, and it has no comparison with the period before.
 */
export function useReport(list: string, period: Period, reader: Reader = 'person'): { state: ReportState; retry: () => void } {
  const online = useSignal();
  const away = useStanding().kind === 'no-signal';
  const [tries, setTries] = useState(0);
  const query = queryOf(period);
  const previous = reader === 'client' ? null : periodBefore(period);
  const beforeQuery = previous && queryOf(previous);
  const key = [list, reader, period.kind, query.from, query.to, query.offsetMinutes].join('|');
  const [held, setHeld] = useState<{ key: string; state: ReportState }>({ key, state: LOADING });

  useEffect(() => {
    let live = true;
    void Promise.all([keep.readReport(list, query, reader), beforeQuery ? keep.readReport(list, beforeQuery) : null]).then(([read, before]) => {
      if (live) setHeld((was) => ({ key, state: settle(was.key === key ? was.state : LOADING, read, before) }));
    });
    return () => {
      live = false;
    };
    // `key` says all of the list and the two queries; they are fresh objects every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, online, away, tries]);

  return {
    // Another period's report is never drawn under this one's name, not even for a frame.
    state: held.key === key ? held.state : LOADING,
    retry: () => {
      setHeld({ key, state: LOADING });
      setTries((count) => count + 1);
    },
  };
}
