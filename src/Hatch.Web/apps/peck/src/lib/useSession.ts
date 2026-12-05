import { useSyncExternalStore } from 'react';
import { keep, type Marker } from '../keep';

/** Whether this phone has signed out, kept live across a refresh, a commit and another window's own sign-out. */
export function useSession(): Marker {
  return useSyncExternalStore(keep.subscribe, () => keep.marker(), () => keep.marker());
}
