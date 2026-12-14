import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep } from '../keep';
import type { HeldWorkSession, WorkSessionCard } from '../keep/workSession';

/** How often the elapsed time moves while a screen is open: hours and minutes, so a minute. */
export const TICK_MS = 60_000;

/**
 * The work session on this phone, read fresh each time `keep` moves, here or in another window, and a `now`
 * that moves each minute while a session runs and the screen is open. `ready` is true once the phone has been
 * asked, so nothing draws for the moment before it knows. A phone that cannot be read, or holds another
 * person's lists, holds no session. `card` is the one that just ended, until **Done**.
 */
export type WorkSessionState = { ready: boolean; session: HeldWorkSession | null; card: WorkSessionCard | null; now: Date };

export function useWorkSession(): WorkSessionState {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const card = useSyncExternalStore(keep.subscribe, keep.workSessionCard, keep.workSessionCard);
  const [held, setHeld] = useState<{ ready: boolean; session: HeldWorkSession | null }>({ ready: false, session: null });
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    let live = true;
    void keep.workSession().then(
      (session) => {
        if (!live) return;
        setHeld({ ready: true, session });
        setNow(new Date());
      },
      () => {
        if (live) setHeld({ ready: true, session: null });
      },
    );
    return () => {
      live = false;
    };
  }, [version]);

  const counting = held.session !== null;
  useEffect(() => {
    if (!counting) return;
    const tick = setInterval(() => setNow(new Date()), TICK_MS);
    return () => clearInterval(tick);
  }, [counting]);

  return { ready: held.ready, session: held.session, card, now };
}
