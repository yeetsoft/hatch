import { useEffect, useState } from 'react';
import { keep } from '../keep';
import type { RoundingStep, SessionsQuery, SessionsResult, TimeSession } from '../keep/timeMonth';
import { useSignal } from './useSignal';
import { useStanding } from './useStanding';
import { useWorkSession } from './useWorkSession';

export type TimeState =
  | { kind: 'loading' }
  | { kind: 'ready'; sessions: TimeSession[]; rounding: RoundingStep }
  | { kind: 'no-signal' }
  | { kind: 'signed-out' }
  | { kind: 'failed' };

const LOADING: TimeState = { kind: 'loading' };

/** What a read leaves on screen, given what is there for the same month: a month drawn stays through a read that brings none back. */
export function settle(held: TimeState, read: SessionsResult): TimeState {
  if (read.kind === 'ok') return { kind: 'ready', sessions: read.sessions, rounding: read.rounding };
  return held.kind === 'ready' ? held : { kind: read.kind };
}

/**
 * The sessions of a month, read from Hatch: when the month changes, when the signal comes or goes, when `retry` is
 * asked, and when the running session changes, so clocking in or out shows at once. `refresh` reads again the same
 * way, but quietly: the month stays drawn, with nothing dropping to loading while it does.
 */
export function useTimeMonth(query: SessionsQuery): { state: TimeState; retry: () => void; refresh: () => void } {
  const online = useSignal();
  const away = useStanding().kind === 'no-signal';
  const running = useWorkSession().session;
  // The session is a fresh object each time the phone is read; what changes it is its id and its end.
  const clock = running === null ? 'none' : `${running.id}|${running.startedAt}`;
  const [tries, setTries] = useState(0);
  const key = [query.from, query.to, query.offsetMinutes].join('|');
  const [held, setHeld] = useState<{ key: string; state: TimeState }>({ key, state: LOADING });

  useEffect(() => {
    let live = true;
    void keep.readSessions(query).then((read) => {
      if (live) setHeld((was) => ({ key, state: settle(was.key === key ? was.state : LOADING, read) }));
    });
    return () => {
      live = false;
    };
    // `key` says all of the query; it is a fresh object every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, online, away, tries, clock]);

  return {
    // Another month's sessions are never drawn under this one's name, not even for a frame.
    state: held.key === key ? held.state : LOADING,
    retry: () => {
      setHeld({ key, state: LOADING });
      setTries((count) => count + 1);
    },
    refresh: () => setTries((count) => count + 1),
  };
}
