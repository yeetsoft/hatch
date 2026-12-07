import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep } from '../keep';

/**
 * Whether the person keeps a clock, read afresh each time `keep` moves, which is also how another window's
 * change, and a refresh that took Hatch's value, reach it. `undefined` until the first read, so a clock is
 * never started or drawn before it is known.
 */
export function useClockOn(): boolean | undefined {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [on, setOn] = useState<boolean | undefined>(undefined);

  useEffect(() => {
    let live = true;
    void keep
      .clockOn()
      .then((value) => {
        if (live) setOn(value);
      })
      .catch(() => {
        // A phone that cannot read its own copy keeps no clock; the strip says why.
        if (live) setOn(undefined);
      });
    return () => {
      live = false;
    };
  }, [version]);

  return on;
}
