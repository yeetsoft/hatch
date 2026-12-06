import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep, type ShownList } from '../keep';

/**
 * The list with this key, as `keep` has it, read fresh each time `keep`
 * moves. `none` is answered only once the phone has tried Hatch at least
 * once, or the list is found: before that a key nothing has yet and a key
 * whose list simply has not been read look the same, and the screen must not
 * say `none` for the second.
 */
export type ShownListState = { kind: 'loading' } | { kind: 'found'; list: ShownList } | { kind: 'none' };

/** What was read, and the version of `keep` the read began at. */
type Read = { state: ShownListState; at: number };

/**
 * `held` keeps the list as it was when it turned true: the reads carry on
 * behind it, so nobody else's new order moves a row from under a finger, and
 * the list shown stays still until the hold is let go. It is let go only once
 * the read at `keep`'s newest version is in, in the very render that shows it:
 * the person's own drop has been kept by then, so no frame draws the order it
 * had before the drop.
 */
export function useShownList(key: string, held: boolean = false): ShownListState {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [read, setRead] = useState<Read>({ state: { kind: 'loading' }, at: -1 });
  const [frozen, setFrozen] = useState<ShownListState | null>(null);

  useEffect(() => {
    let live = true;
    void keep.shownList(key).then((found) => {
      if (!live) return;
      if (found) {
        setRead({ state: { kind: 'found', list: found }, at: version });
        return;
      }
      setRead({ state: keep.status().lastTried !== null ? { kind: 'none' } : { kind: 'loading' }, at: version });
    });
    return () => {
      live = false;
    };
  }, [key, version]);

  // Set while rendering, so React draws once more before anything is painted.
  if (held && frozen === null) setFrozen(read.state);
  else if (!held && frozen !== null && read.at >= version) setFrozen(null);

  return frozen ?? read.state;
}
