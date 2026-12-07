import { useSyncExternalStore } from 'react';
import { keep } from '../keep';
import { CLEAR, createStanding, type Standing, type StandingStore } from './standing';

// Made when first used, so importing this touches no page and no database.
let store: StandingStore | undefined;
const standing = (): StandingStore =>
  (store ??= createStanding({
    keep,
    page: globalThis,
    timers: {
      setTimeout: (run, ms) => globalThis.setTimeout(run, ms),
      clearTimeout: (handle) => globalThis.clearTimeout(handle as number),
      now: () => Date.now(),
    },
  }));

// Named once, so React does not subscribe again on every render.
const subscribe = (listener: () => void) => standing().subscribe(listener);
const snapshot = () => standing().get();
const server = () => CLEAR;

/** Where Peck stands with Hatch now; moves as it changes. */
export function useStanding(): Standing {
  return useSyncExternalStore(subscribe, snapshot, server);
}
