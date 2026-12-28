import { createContext, useContext, useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { readRunning } from './clockedIn';
import { usePeck } from './usePeck';

/** Null until the read answers, and for the whole load if it fails or nobody is clocked in: the default is what
    every render without a provider sees, so nothing that does not mount one draws the mark. */
const ClockedInContext = createContext<number | null>(null);

/**
 * Holds when the person's running work session started, so the bar and the phone's menu read one answer. It asks
 * only while Peck is on - the public demo answers Peck as off, so it never asks - when Peck turns out to be on,
 * and when the window comes back into view. No timer asks; the clock is drawn from the start held here.
 */
export function ClockedInProvider({ children }: { children: ReactNode }) {
  const peck = usePeck();
  const [startedAt, setStartedAt] = useState<number | null>(null);

  useEffect(() => {
    if (!peck) return;

    // An answer that arrives after a newer ask, or after this effect ended, is dropped.
    let latest = 0;
    const ask = () => {
      const mine = ++latest;
      void readRunning().then((answer) => {
        if (mine === latest) setStartedAt(answer);
      });
    };
    const onVisible = () => {
      if (document.visibilityState === 'visible') ask();
    };

    ask();
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      latest++;
      document.removeEventListener('visibilitychange', onVisible);
    };
  }, [peck]);

  return <ClockedInContext.Provider value={peck ? startedAt : null}>{children}</ClockedInContext.Provider>;
}

/** When the running session started, as milliseconds, or null where nothing is to be drawn. */
export const useClockedIn = (): number | null => useContext(ClockedInContext);
