import { useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { useUtilization } from '../lib/useUtilization';
import { UtilizationContext } from '../lib/useUtilizationContext';

/** How often the phrases are re-read. The reading itself polls at the same
    pace; this timer still earns its keep so `resets in 1h 20m` does not sit
    still between polls while the ring beside it says otherwise. */
const TICK_MS = 30 * 1000;

/**
 * Runs `useUtilization()` and the clock once, for the battery and the gear's
 * usage row to share. Sits beside <AttentionProvider> (App.tsx).
 */
export function UtilizationProvider({ children }: { children: ReactNode }) {
  const { reading, refresh } = useUtilization();
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), TICK_MS);
    return () => clearInterval(timer);
  }, []);

  const value = useMemo(() => ({ reading, refresh, now }), [reading, refresh, now]);

  return <UtilizationContext.Provider value={value}>{children}</UtilizationContext.Provider>;
}
