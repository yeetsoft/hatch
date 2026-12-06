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

export function useShownList(key: string): ShownListState {
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const [state, setState] = useState<ShownListState>({ kind: 'loading' });

  useEffect(() => {
    let live = true;
    void keep.shownList(key).then((found) => {
      if (!live) return;
      if (found) {
        setState({ kind: 'found', list: found });
        return;
      }
      setState(keep.status().lastTried !== null ? { kind: 'none' } : { kind: 'loading' });
    });
    return () => {
      live = false;
    };
  }, [key, version]);

  return state;
}
