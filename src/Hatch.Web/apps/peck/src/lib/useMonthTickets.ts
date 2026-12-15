import { useEffect, useState } from 'react';
import { keep } from '../keep';
import type { MonthTicket, MonthTicketsQuery, MonthTicketsResult } from '../keep/monthTickets';
import { useSignal } from './useSignal';
import { useStanding } from './useStanding';
import { useWorkSession } from './useWorkSession';

export type MonthTicketsState =
  | { kind: 'loading' }
  | { kind: 'ready'; tickets: MonthTicket[]; hidden: number }
  | { kind: 'no-signal' }
  | { kind: 'signed-out' }
  | { kind: 'failed' };

const LOADING: MonthTicketsState = { kind: 'loading' };

/** What a read leaves on screen, given what is there for the same month: a month drawn stays through a read that brings none back. */
export function settle(held: MonthTicketsState, read: MonthTicketsResult): MonthTicketsState {
  if (read.kind === 'ok') return { kind: 'ready', tickets: read.tickets, hidden: read.hidden };
  return held.kind === 'ready' ? held : { kind: read.kind };
}

/**
 * The tickets a month's sessions name, read from Hatch: when the month changes, when the signal comes or goes, when
 * `retry` is asked, and when the running session changes, so clocking in with a ticket in the purpose shows at once.
 */
export function useMonthTickets(query: MonthTicketsQuery): { state: MonthTicketsState; retry: () => void } {
  const online = useSignal();
  const away = useStanding().kind === 'no-signal';
  const running = useWorkSession().session;
  // The session is a fresh object each time the phone is read; what changes it is its id and its start.
  const clock = running === null ? 'none' : `${running.id}|${running.startedAt}`;
  const [tries, setTries] = useState(0);
  const key = [query.month, query.offsetMinutes].join('|');
  const [held, setHeld] = useState<{ key: string; state: MonthTicketsState }>({ key, state: LOADING });

  useEffect(() => {
    let live = true;
    void keep.readMonthTickets(query).then((read) => {
      if (live) setHeld((was) => ({ key, state: settle(was.key === key ? was.state : LOADING, read) }));
    });
    return () => {
      live = false;
    };
    // `key` says all of the query; it is a fresh object every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, online, away, tries, clock]);

  return {
    // Another month's tickets are never drawn under this one's name, not even for a frame.
    state: held.key === key ? held.state : LOADING,
    retry: () => {
      setHeld({ key, state: LOADING });
      setTries((count) => count + 1);
    },
  };
}
