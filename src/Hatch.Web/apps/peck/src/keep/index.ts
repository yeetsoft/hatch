import { createKeep } from './keep';
import { MARKER_KEY } from './signOut';

export { readMe, type PeckMe } from './me';
export type { FindResult, FoundTicket } from './findTickets';
export type { ListReport, ReportResult } from './report';
export type { MonthTicket, MonthTicketsQuery, MonthTicketsResult } from './monthTickets';
export type { RoundingStep, SessionsQuery, SessionsResult, TimeNote, TimeSession, TodoLine } from './timeMonth';
export type { FileResult } from './api';
export type { CallOutcome, Keep, KeepPage, OwedShown, OwnKey, Person } from './keep';
export type { AskedByValue, Aside, AsideWhy, ChangeInput, EditInput, FieldValues, HeldField, MakeFields, QueuedChange, SourceValue, Waiting, What } from './changes';
export type { SendState } from './send';
export { LONG_SECONDS } from './stretch';
export type { Answer, Owed, Stretch } from './stretch';
export { decideSignOut, type Leaving, type Marker, type SignOutChoice } from './signOut';
export type { Failure, KeptList, KeptProject, Owner, Status, Stranger, ListFull, ListSummary, ShownList, ShownTodo, TodoFull } from './types';

/** Peck's one copy of the person's lists and queue of changes, on this browser's real database and clock. */
export const keep = createKeep({
  fetch: (input, init) => globalThis.fetch(input, init),
  // Looked at when it is used, so a build step or a test that imports this has nothing to open.
  get indexedDB() {
    return globalThis.indexedDB;
  },
  session: {
    read: () => globalThis.localStorage?.getItem(MARKER_KEY) ?? null,
    write: (value) => globalThis.localStorage?.setItem(MARKER_KEY, value),
    clear: () => globalThis.localStorage?.removeItem(MARKER_KEY),
  },
  get storage() {
    return globalThis.navigator?.storage;
  },
  get locks() {
    return globalThis.navigator?.locks;
  },
  onLine: () => globalThis.navigator?.onLine ?? true,
  now: () => new Date(),
  channel: () => (typeof BroadcastChannel === 'function' ? new BroadcastChannel('peck-keep') : undefined),
});
