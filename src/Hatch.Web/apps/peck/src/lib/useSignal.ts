import { useSyncExternalStore } from 'react';

function subscribe(listener: () => void): () => void {
  globalThis.addEventListener?.('online', listener);
  globalThis.addEventListener?.('offline', listener);
  return () => {
    globalThis.removeEventListener?.('online', listener);
    globalThis.removeEventListener?.('offline', listener);
  };
}

const snapshot = (): boolean => globalThis.navigator?.onLine ?? true;
const server = (): boolean => true;

/**
 * Whether the browser says there is signal, as it changes. What waits for
 * signal and is never queued - making a list, changing its people - reads
 * this, so its control can be disabled with a line saying why.
 */
export function useSignal(): boolean {
  return useSyncExternalStore(subscribe, snapshot, server);
}
