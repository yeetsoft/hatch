import { useSyncExternalStore } from 'react';

/** Peck wears no look (`data-look` is Focus's own) and keeps no theme choice:
    the shared editor is coloured for whatever the device itself says. */
const DARK = '(prefers-color-scheme: dark)';

/** Pure, so it tests with no `matchMedia` to ask: what a query's `matches` resolves to. */
export function schemeOf(matches: boolean): 'light' | 'dark' {
  return matches ? 'dark' : 'light';
}

function subscribe(listener: () => void): () => void {
  if (typeof matchMedia === 'undefined') return () => {};
  const query = matchMedia(DARK);
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

const snapshot = (): 'light' | 'dark' => schemeOf(typeof matchMedia !== 'undefined' && matchMedia(DARK).matches);
const server = (): 'light' | 'dark' => 'light';

/** The device's light or dark setting, as it changes. `'light'` where there is no `matchMedia` to ask. */
export function useResolvedTheme(): 'light' | 'dark' {
  return useSyncExternalStore(subscribe, snapshot, server);
}
