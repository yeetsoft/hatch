import { useCallback, useEffect, useState } from 'react';
import { keep } from '../keep';
import type { TimeSession } from '../keep/timeMonth';
import type { ReadSessionOutcome } from '../keep/workSession';
import { useSignal } from './useSignal';
import { useStanding } from './useStanding';
import { useWorkSession } from './useWorkSession';

export type SessionState =
  | { kind: 'loading' }
  | { kind: 'ready'; session: TimeSession }
  /** Hatch has no session of the person's by this id: deleted, or never theirs. */
  | { kind: 'missing' }
  | { kind: 'no-signal' }
  | { kind: 'signed-out' }
  | { kind: 'failed' };

const LOADING: SessionState = { kind: 'loading' };

/** What a read leaves on screen, given what is there for the same session: one drawn stays through a read that brings none back. */
export function settle(held: SessionState, read: ReadSessionOutcome): SessionState {
  if (read.kind === 'ok') return { kind: 'ready', session: read.session };
  if (read.kind === 'missing') return { kind: 'missing' };
  if (held.kind === 'ready') return held;
  return read.kind === 'needs-signal' ? { kind: 'no-signal' } : read.kind === 'signed-out' ? { kind: 'signed-out' } : { kind: 'failed' };
}

/**
 * One session, read from Hatch: when the page opens, when the signal comes or goes, when `retry` is asked, and when the
 * running session changes, so **Clock out** in the bar turns a running page into an ended one. A reread is quiet: the
 * session stays drawn. `replaceSession` puts an answer Hatch gave to a change in its place without another read.
 */
export function useWorkSessionPage(id: string): { state: SessionState; retry: () => void; replaceSession: (session: TimeSession) => void } {
  const online = useSignal();
  const away = useStanding().kind === 'no-signal';
  const running = useWorkSession().session;
  const clock = running === null ? 'none' : `${running.id}|${running.startedAt}`;
  const [tries, setTries] = useState(0);
  const [held, setHeld] = useState<{ id: string; state: SessionState }>({ id, state: LOADING });

  useEffect(() => {
    let live = true;
    void keep.readSession(id).then(
      (read) => {
        if (live) setHeld((was) => ({ id, state: settle(was.id === id ? was.state : LOADING, read) }));
      },
      () => {
        if (live) setHeld((was) => ({ id, state: settle(was.id === id ? was.state : LOADING, { kind: 'failed' }) }));
      },
    );
    return () => {
      live = false;
    };
  }, [id, online, away, tries, clock]);

  const replaceSession = useCallback((session: TimeSession) => setHeld({ id, state: { kind: 'ready', session } }), [id]);

  return {
    // Another session is never drawn under this one's name, not even for a frame.
    state: held.id === id ? held.state : LOADING,
    retry: () => {
      setHeld({ id, state: LOADING });
      setTries((count) => count + 1);
    },
    replaceSession,
  };
}
