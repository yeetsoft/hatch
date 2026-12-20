import { useSyncExternalStore } from 'react';

/**
 * Whether Peck is running installed, in a window of its own.
 *
 * This is the twin of `useStandalone` in the board's `apps/hatch/src/lib/viewport.ts`,
 * kept in Peck because one app cannot import another's source, and moving the
 * board's helper into `@hatch/ui` would edit it and its tests for no gain.
 * The same two signals: the display mode, and iOS Safari's own `navigator.standalone`.
 */
const STANDALONE = '(display-mode: standalone)';

/** `navigator.standalone` is iOS Safari's own flag, non-standard and absent from lib.dom's Navigator type. */
interface NavigatorWithStandalone extends Navigator {
  standalone?: boolean;
}

/** Whether the app is installed, given the two raw signals. */
export function isStandalone(matchesDisplayMode: boolean, iosStandalone: boolean): boolean {
  return matchesDisplayMode || iosStandalone;
}

function subscribe(listener: () => void): () => void {
  if (typeof matchMedia === 'undefined') return () => {};
  const query = matchMedia(STANDALONE);
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

/** Both signals, read now. Bare globals, so a test can stub them. */
export const readStandalone = (): boolean =>
  isStandalone(
    typeof matchMedia !== 'undefined' && matchMedia(STANDALONE).matches,
    typeof navigator !== 'undefined' && Boolean((navigator as NavigatorWithStandalone).standalone),
  );
const server = (): boolean => false;

/** Whether Peck is installed, as it changes. False where there is nothing to ask, and on the server. */
export function useStandalone(): boolean {
  return useSyncExternalStore(subscribe, readStandalone, server);
}
