import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep, type Stretch } from '../keep';

/**
 * The stretch open on this phone, read afresh each time `keep` moves, which is also how another window's
 * change reaches it. `undefined` until the first read and where none is open, so a clock is never drawn
 * before it is known.
 */
export function useStretch(): Stretch | undefined {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [stretch, setStretch] = useState<Stretch | undefined>(undefined);

  useEffect(() => {
    let live = true;
    void keep
      .stretch()
      .then((open) => {
        if (live) setStretch(open);
      })
      .catch(() => {
        // A phone that cannot read its own copy draws no clock; the strip says why.
        if (live) setStretch(undefined);
      });
    return () => {
      live = false;
    };
  }, [version]);

  return stretch;
}
