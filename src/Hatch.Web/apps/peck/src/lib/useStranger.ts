import { useSyncExternalStore } from 'react';
import { keep, type Stranger } from '../keep';

/** Set where the person signed in is not the one this phone's lists belong to. */
export function useStranger(): Stranger | null {
  return useSyncExternalStore(keep.subscribe, () => keep.stranger(), () => null);
}
