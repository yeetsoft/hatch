import { createKeep } from './keep';

export { readMe, type PeckMe } from './me';
export type { Keep, KeepPage } from './keep';
export type { Failure, KeptList, Owner, Status, ListFull, ListSummary, TodoFull } from './types';

/** Peck's one copy of the person's lists, on this browser's real database and clock. */
export const keep = createKeep({
  fetch: (input, init) => globalThis.fetch(input, init),
  // Looked at when it is used, so a build step or a test that imports this has nothing to open.
  get indexedDB() {
    return globalThis.indexedDB;
  },
  get storage() {
    return globalThis.navigator?.storage;
  },
  now: () => new Date(),
});
