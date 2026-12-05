/**
 * Every kind of change Peck can make, with the shape of each. They are the ones
 * `POST /api/todos/changes` takes, as `api-reference.md#a-queue-of-changes`
 * describes them: Peck has no words of its own for a change. `pick`, the answer
 * to a clash, comes with sending.
 *
 * A todo is named by its key, or, for one made on this phone, by the id of the
 * `make` that made it. A key never parses as a UUID, so one field serves.
 */

import type { TodoFull } from './types';

/** How many todos a `place` names on each side, nearest first. */
export const MOST_NEIGHBOURS = 5;

/** Who asked for a todo, as it is sent. `{}` clears it. */
export type AskedByValue = { name?: string; personId?: string | null };

/** Where a todo's ask came from, as it is sent. `{}` clears it. */
export type SourceValue = { kind?: string; quote?: string | null; link?: string | null };

/** What each field of an `edit` becomes. Hatch refuses a null: an empty text or `{}` clears a field. */
export type FieldValues = {
  title: string;
  description: string;
  specification: string;
  dueAt: string;
  askedBy: AskedByValue;
  source: SourceValue;
};

/** The fields of an `edit` as a caller sends them: only what each becomes. */
export type EditInput = { [K in keyof FieldValues]?: { to: FieldValues[K] } };

/** The fields of an `edit` as they are kept: with what each held when the person last saw it. A `was` of null held nothing. */
export type EditFields = { [K in keyof FieldValues]?: { was?: FieldValues[K] | null; to: FieldValues[K] } };

/** The body of the add. Hatch's changes have no assignee edit, so a todo is given to somebody only as it is made. */
export type MakeFields = {
  title: string;
  description?: string;
  dueAt?: string;
  assignee?: { kind: 'person'; id: string };
  askedBy?: AskedByValue;
  source?: SourceValue;
};

type State = TodoFull['state'];

/** What every kind carries but those that say what a field held. */
type Plain =
  | { kind: 'make'; list: string; fields: MakeFields }
  | { kind: 'place'; todo: string; above: string[]; below: string[] }
  | { kind: 'comment'; todo: string; body: string }
  /** `after` empty puts the line at the top, so nothing is today. */
  | { kind: 'today'; list: string; after: string }
  | { kind: 'file'; todo: string; project: string; type: string };

/** What a caller hands to `keep.change`. Peck fills in what each field held. */
export type ChangeInput =
  | Plain
  | { kind: 'edit'; todo: string; fields: EditInput }
  | { kind: 'state'; todo: string; state: State; afterKey?: string; beforeKey?: string };

/** A change as it goes to Hatch, without its id and time. */
export type WireChange =
  | Plain
  | { kind: 'edit'; todo: string; fields: EditFields }
  | { kind: 'state'; todo: string; state: State; was?: State; afterKey?: string; beforeKey?: string };

/**
 * One change waiting on this phone. The wire fields are the route's, beside the
 * `id` it is answered under. `madeAt`, on the phone's clock in ms since the
 * epoch, is sent as `happenedAt`. `seq` is its place in the queue and is never
 * sent. `list` is the key of the list it is for: a `make` and a `today` send it,
 * and no other kind does.
 */
export type QueuedChange = { seq: number; id: string; madeAt: number; list: string } & WireChange;

/** What the latest change to a todo did, for the mark beside it. */
export type What = 'added' | 'renamed' | 'edited' | 'done' | 'dropped' | 'reopened' | 'moved' | 'commented' | 'filed';

/** What waits on this phone for one todo. */
export type Waiting = { count: number; latest: { what: What; at: number } | null };

/** The todo a change is about; null for a `today`, which is about a list's line. */
export function todoOf(change: QueuedChange): string | null {
  if (change.kind === 'make') return change.id;
  return change.kind === 'today' ? null : change.todo;
}

function whatOf(change: Exclude<QueuedChange, { kind: 'today' }>): What {
  switch (change.kind) {
    case 'make':
      return 'added';
    case 'edit':
      return Object.keys(change.fields).join() === 'title' ? 'renamed' : 'edited';
    case 'state':
      return change.state === 'open' ? 'reopened' : change.state;
    case 'place':
      return 'moved';
    case 'comment':
      return 'commented';
    case 'file':
      return 'filed';
  }
}

export function waitingFor(todo: string, changes: QueuedChange[]): Waiting {
  const own = changes.filter((change) => todoOf(change) === todo) as Exclude<QueuedChange, { kind: 'today' }>[];
  const last = own.at(-1);
  return { count: own.length, latest: last ? { what: whatOf(last), at: last.madeAt } : null };
}
