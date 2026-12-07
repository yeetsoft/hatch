import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep, type OwedShown } from '../keep';

/**
 * The stretches owed an answer, oldest first, read afresh each time `keep`
 * moves. `undefined` until the first read, so a sheet is never drawn before it
 * is known whether one is owed.
 */
export function useOwed(): OwedShown[] | undefined {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [owed, setOwed] = useState<OwedShown[] | undefined>(undefined);

  useEffect(() => {
    let live = true;
    void keep
      .owed()
      .then((list) => {
        if (live) setOwed(list);
      })
      .catch(() => {
        // A phone that cannot read its own copy owes nothing to ask about; the strip says why.
        if (live) setOwed([]);
      });
    return () => {
      live = false;
    };
  }, [version]);

  return owed;
}
