import { useSyncExternalStore } from 'react';

/** Below this width a day of the calendar has no room to name its sessions, and shows a count and a total. */
const NARROW = '(max-width: 48rem)';

function subscribe(listener: () => void): () => void {
  if (typeof matchMedia === 'undefined') return () => {};
  const query = matchMedia(NARROW);
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

const snapshot = (): boolean => typeof matchMedia !== 'undefined' && matchMedia(NARROW).matches;
const server = (): boolean => false;

/** Whether the screen is a phone's width, as it changes. False where there is no `matchMedia` to ask. */
export function useNarrow(): boolean {
  return useSyncExternalStore(subscribe, snapshot, server);
}
