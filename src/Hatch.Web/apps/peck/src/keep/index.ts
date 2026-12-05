import { createKeep } from './keep';

export { readMe, type PeckMe } from './me';
export type { Keep, KeepPage } from './keep';
export type { AskedByValue, ChangeInput, EditInput, FieldValues, MakeFields, QueuedChange, SourceValue, Waiting, What } from './changes';
export type { Failure, KeptList, Owner, Status, ListFull, ListSummary, ShownList, ShownTodo, TodoFull } from './types';

/** Peck's one copy of the person's lists and queue of changes, on this browser's real database and clock. */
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
  channel: () => (typeof BroadcastChannel === 'function' ? new BroadcastChannel('peck-keep') : undefined),
});
