import { useEffect, useState } from 'react';

const TICK_MS = 60_000;

/** The current moment, ticking every 60 seconds so an age and the day roll over while the screen is open. */
export function useNow(): Date {
  const [now, setNow] = useState(() => new Date());

  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), TICK_MS);
    return () => clearInterval(timer);
  }, []);

  return now;
}
