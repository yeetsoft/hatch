/**
 * Every kind of change Peck can make, with the shape of each. They are the ones
 * `POST /api/todos/changes` takes, as `api-reference.md#a-queue-of-changes`
 * describes them: Peck has no words of its own for a change. `pick` is the
 * answer to a clash, and names the held change by its id, never a todo.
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
export type SourceValue = { kind?: string; quote?: string | null; link?: string | null; name?: string | null };

/** What each field of an `edit` becomes. Hatch refuses a null: an empty text or `{}` clears a field. */
export type FieldValues = {
  title: string;
  description: string;
  specification: string;
  dueAt: string;
  askedBy: AskedByValue;
  source: SourceValue;
  needsTicket: boolean;
  leftOutOfReport: boolean;
};

/** The fields of an `edit` as a caller sends them: only what each becomes. */
export type EditInput = { [K in keyof FieldValues]?: { to: FieldValues[K] } };

/** The fields of an `edit` as they are kept: with what each held when the person last saw it. A `was` of null held nothing. */
export type EditFields = { [K in keyof FieldValues]?: { was?: FieldValues[K] | null; to: FieldValues[K] } };

/** The body of the add. Who has a todo after it is made changes by an `assign`, never an `edit`. */
export type MakeFields = {
  title: string;
  description?: string;
  dueAt?: string;
  assignee?: { kind: 'person'; id: string };
  askedBy?: AskedByValue;
  source?: SourceValue;
  needsTicket?: boolean;
  /**
   * Makes this todo as the second half of a split: the key of the open todo it is split from, or the id of the `make` that made
   * that one on this phone. It takes the first's asker, source, due date and holder, so none of those are sent beside it.
   */
  splitFromKey?: string;
};

type State = TodoFull['state'];

/** The fields a clash can hold back, as `api-reference.md#picking-a-side` names them. */
export const CLASH_FIELDS = ['title', 'description', 'specification', 'dueAt', 'askedBy', 'source', 'leftOutOfReport', 'state', 'assignee'] as const;
export type ClashField = (typeof CLASH_FIELDS)[number];

/** What every kind carries but those that say what a field held. */
type Plain =
  | { kind: 'make'; list: string; fields: MakeFields }
  | { kind: 'place'; todo: string; above: string[]; below: string[] }
  /** `repeat` makes it a repeat-ask comment: the todo was asked for again, by `askedBy`, in `meeting`. */
  | { kind: 'comment'; todo: string; body: string; repeat?: { askedBy?: AskedByValue; meeting?: string } }
  /** `after` empty puts the line at the top, so nothing is today. */
  | { kind: 'today'; list: string; after: string }
  /** `title` is always sent; `description` only where the phone knows the todo's notes or the person wrote one, so Hatch otherwise uses the todo's own. */
  | { kind: 'file'; todo: string; project: string; type: string; title?: string; description?: string }
  /** Gives a todo to a person, or to nobody. Not a clashing field: the last write stands, so it says nothing of what it replaced. */
  | { kind: 'assign'; todo: string; assignee: { kind: 'person'; id: string } | null }
  /** Makes a todo wait on a ticket. `shown` is for the screen only - the ticket's title and column, for the row laid before Hatch sends one - and is never sent. */
  | { kind: 'wait'; todo: string; ticket: string; shown?: { title: string; column: string } }
  /** Stops a todo waiting on a ticket. */
  | { kind: 'unwait'; todo: string; ticket: string }
  /** Says a draft on a todo was sent, by a person: `comment` is the draft's id. It sends nothing and leaves the todo open. */
  | { kind: 'sent'; todo: string; comment: number }
  /**
   * A stretch of time spent on a todo, as it ended. `startedAt` is an ISO time, `ranSeconds` whole. Nothing sets
   * `countedSeconds`: Hatch counts what it is told, and the phone's own count is a stand-in until it answers.
   */
  | { kind: 'time'; todo: string; startedAt: string; ranSeconds: number; countedSeconds?: number }
  /**
   * Hands a todo to a person, or to the caller's own agent (`to.kind` `key`, the agent's id), with a note, and says who had it.
   * Unlike an `assign`, it clashes on `assignee`: `was` is who had it when the person last saw it.
   */
  | { kind: 'handoff'; todo: string; to: { kind: 'person' | 'key'; id: string }; note?: string; was?: { kind: string; id: string } | null }
  /** The answer to a clash: which side of one field of the held-back change `change` to keep. Names no list and no todo. */
  | { kind: 'pick'; change: string; field: ClashField; keep: 'mine' | 'theirs' }
  /** Turns the person's clock on or off, for every device they use. Names no todo; `list` is empty and never sent. */
  | { kind: 'clock'; on: boolean };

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

/** One field a clash held back, as `POST /api/todos/changes` answers it. */
export type HeldField = { field: string; sent: unknown; now: unknown; by: string | null; at: string | null };

/** What `POST /api/todos/changes` answers for one change sent, in the order sent. */
export type ChangeResult = { id: string; outcome: string; key?: string; reason?: string; held?: HeldField[] };

/** Why a change was set aside. */
export type AsideWhy = { kind: 'clash'; held: HeldField[] } | { kind: 'refused'; reason: string };

/**
 * A change Hatch held back or refused, kept beside the queue until the person
 * chooses (HA-3060). `change` is the queued change, trimmed to what was held
 * back for a `clash` (the whole change for a `state`); whole for a `refused`.
 * `seq` is its place in the queue it waited in, so the screen lays `aside` and
 * the queue together in the order made. `at` is when it was set aside, on the
 * phone's clock.
 */
export type Aside = { id: string; seq: number; change: QueuedChange; why: AsideWhy; at: number };

/** The todo a change names as a neighbour, never as the one it is about. */
function neighboursOf(change: QueuedChange): string[] {
  if (change.kind === 'place') return [...change.above, ...change.below];
  if (change.kind === 'state') return [change.afterKey, change.beforeKey].filter((key): key is string => key !== undefined);
  return [];
}

/** Whether `change` names `id` as the todo it is about, or, for a `today`, as the line it follows, or, for a split `make`, as the todo it is split from. Never as a neighbour. */
export function namesAsOwn(change: QueuedChange, id: string): boolean {
  if (change.kind === 'today') return change.after === id;
  if (change.kind === 'make') return change.fields.splitFromKey === id;
  return change.kind !== 'pick' && change.kind !== 'clock' && change.todo === id;
}

/** Every id `change` names, as the todo it is about or as a neighbour, for rewriting a made id to its key. */
export function idsNamed(change: QueuedChange): string[] {
  const own =
    change.kind === 'make'
      ? [change.fields.splitFromKey]
      : change.kind === 'pick' || change.kind === 'clock'
        ? []
        : change.kind === 'today'
          ? [change.after]
          : [change.todo];
  return [...own.filter((id): id is string => id !== undefined && id !== ''), ...neighboursOf(change)];
}

/** `change` with every place it names `from` renamed to `to`; the same change where it names it nowhere. */
export function renamed(change: QueuedChange, from: string, to: string): QueuedChange {
  if (!idsNamed(change).includes(from)) return change;
  switch (change.kind) {
    case 'today':
      return { ...change, after: change.after === from ? to : change.after };
    case 'place':
      return {
        ...change,
        above: change.above.map((id) => (id === from ? to : id)),
        below: change.below.map((id) => (id === from ? to : id)),
      };
    case 'state':
      return {
        ...change,
        todo: change.todo === from ? to : change.todo,
        afterKey: change.afterKey === from ? to : change.afterKey,
        beforeKey: change.beforeKey === from ? to : change.beforeKey,
      };
    case 'make':
      return { ...change, fields: { ...change.fields, splitFromKey: change.fields.splitFromKey === from ? to : change.fields.splitFromKey } };
    case 'pick':
    case 'clock':
      return change;
    default:
      return { ...change, todo: change.todo === from ? to : change.todo };
  }
}

/** What the latest change to a todo did, for the mark beside it. */
export type What = 'added' | 'renamed' | 'edited' | 'done' | 'dropped' | 'reopened' | 'moved' | 'commented' | 'filed' | 'assigned' | 'waited' | 'stopped' | 'handedOff' | 'timed' | 'sent';

/** What waits on this phone for one todo. */
export type Waiting = { count: number; latest: { what: What; at: number } | null };

/** The todo a change is about; null for a `today`, which is about a list's line, for a `pick`, which is about a held change, and for a `clock`, which is about the person. */
export function todoOf(change: QueuedChange): string | null {
  if (change.kind === 'make') return change.id;
  return change.kind === 'today' || change.kind === 'pick' || change.kind === 'clock' ? null : change.todo;
}

/** A change that is about a todo: every kind but `today`, `pick` and `clock`. */
type OfATodo = Exclude<QueuedChange, { kind: 'today' | 'pick' | 'clock' }>;

export function whatOf(change: OfATodo): What {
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
    case 'assign':
      return 'assigned';
    case 'wait':
      return 'waited';
    case 'unwait':
      return 'stopped';
    case 'time':
      return 'timed';
    case 'sent':
      return 'sent';
    case 'handoff':
      return 'handedOff';
  }
}

export function waitingFor(todo: string, changes: QueuedChange[]): Waiting {
  const own = changes.filter((change) => todoOf(change) === todo) as OfATodo[];
  const last = own.at(-1);
  return { count: own.length, latest: last ? { what: whatOf(last), at: last.madeAt } : null };
}

/** `fields` without `field`. */
function withoutKey(fields: EditFields, field: ClashField): EditFields {
  return Object.fromEntries(Object.entries(fields).filter(([name]) => name !== field)) as EditFields;
}

/**
 * What choosing `theirs` for `field` of `todo` does to the queue: the person's
 * own waiting changes to that field are no longer wanted. An `edit` loses the
 * field, and goes whole where none is left; a `state` goes where the field is
 * `state`. Nothing else moves. `changes` are the edits as rewritten, `removedSeqs`
 * the ones that go.
 */
export function dropField(changes: readonly QueuedChange[], todo: string, field: ClashField): { changes: QueuedChange[]; removedSeqs: number[] } {
  const rewritten: QueuedChange[] = [];
  const removedSeqs: number[] = [];

  for (const change of changes) {
    if (!namesAsOwn(change, todo)) continue;

    if (change.kind === 'state' && field === 'state') {
      removedSeqs.push(change.seq);
    } else if (change.kind === 'edit' && field in change.fields) {
      const rest = withoutKey(change.fields, field);
      if (Object.keys(rest).length === 0) removedSeqs.push(change.seq);
      else rewritten.push({ ...change, fields: rest });
    }
  }

  return { changes: rewritten, removedSeqs };
}

/**
 * A set-aside clash with `field` taken out, once it has been answered: out of
 * what Hatch held and out of the change. Null where nothing is left to answer,
 * or for a `state`, which holds nothing else.
 */
export function withoutField(row: Aside, field: ClashField): Aside | null {
  if (row.why.kind !== 'clash' || row.change.kind === 'state') return null;

  const held = row.why.held.filter((one) => one.field !== field);
  if (held.length === 0) return null;

  const change: QueuedChange = row.change.kind === 'edit' ? { ...row.change, fields: withoutKey(row.change.fields, field) } : row.change;
  return { ...row, change, why: { kind: 'clash', held } };
}
