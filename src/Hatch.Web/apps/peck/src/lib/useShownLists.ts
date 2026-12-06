import { useEffect, useState, useSyncExternalStore } from 'react';
import { keep, type ShownList } from '../keep';

/**
 * Every list on the phone, as `keep` has them, read fresh each time `keep`
 * moves. `ready` is true once a list is held or the phone has tried Hatch at
 * least once, so "you are in no list" is never said before the first look.
 * `last` is the list opened last, answered together with the lists so the
 * screen never draws the wrong one first.
 */
export type ShownListsState = { ready: false } | { ready: true; lists: ShownList[]; last: string | undefined };

export function useShownLists(): ShownListsState {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [state, setState] = useState<ShownListsState>({ ready: false });

  useEffect(() => {
    let live = true;
    void (async () => {
      try {
        const lists = await keep.shownLists();
        if (!live) return;
        if (lists.length === 0 && keep.status().lastTried === null) {
          setState({ ready: false });
          return;
        }
        const last = await keep.lastList();
        if (live) setState({ ready: true, lists, last });
      } catch {
        // A phone that cannot read its own copy has no list to show; the strip says why.
        if (live) setState({ ready: false });
      }
    })();
    return () => {
      live = false;
    };
  }, [version]);

  return state;
}
