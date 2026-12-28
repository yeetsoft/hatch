import { createContext, useContext, useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { getPeck } from '../api/client';

/** False until the read answers, and for the whole load if it fails: the
    default is what every render without a provider sees, so nothing that does
    not mount one draws a link. */
const PeckContext = createContext<boolean>(false);

/** The one read: whether Peck is on, with a failed read answering false. */
export async function readPeck(): Promise<boolean> {
  try {
    return (await getPeck()).enabled === true;
  } catch {
    // Deliberately silent - the bar is not where a fetch failure is announced.
    return false;
  }
}

/**
 * Asks once per load whether Peck is on, so the bar and the phone's menu read
 * one answer without each making the call. Silent on failure: the bar is not
 * where a fetch failure is announced, and no answer reads as no link.
 */
export function PeckProvider({ children }: { children: ReactNode }) {
  const [enabled, setEnabled] = useState(false);

  useEffect(() => {
    let cancelled = false;

    void readPeck().then((answer) => {
      if (!cancelled) setEnabled(answer);
    });

    return () => {
      cancelled = true;
    };
  }, []);

  return <PeckContext.Provider value={enabled}>{children}</PeckContext.Provider>;
}

/** Whether Peck is on, for the link to it. */
export const usePeck = (): boolean => useContext(PeckContext);
