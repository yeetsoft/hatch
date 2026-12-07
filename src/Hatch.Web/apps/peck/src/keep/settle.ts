/**
 * What a sent batch does to what is held, once Hatch has answered it: pure,
 * and given everything it needs rather than reaching for the database itself,
 * so `db.ts` can run it inside the transaction that writes its answer.
 */

import { namesAsOwn, renamed, todoOf, withoutField, type Aside, type ChangeResult, type ClashField, type HeldField, type QueuedChange } from './changes';
import type { Held, Plan } from './db';
import { apply } from './overlay';
import type { ListFull, Owner, ShownTodo, TodoFull } from './types';

const KNOWN_OUTCOMES = new Set(['written', 'already_written', 'clash', 'refused']);

/** Why a change naming a todo that was never made is set aside. */
export const NEVER_MADE = 'that todo was never made';

/**
 * Walks `batch` in the order sent, matching each to its answer in `results` by
 * id (case-insensitive, never by position). A missing or unknown answer stops
 * the walk there, leaving that change and all after it as they were.
 */
export function settle(held: Held, batch: readonly QueuedChange[], results: readonly ChangeResult[], now: number): Plan {
  const byId = new Map(results.map((result) => [result.id.toLowerCase(), result]));
  const queue = new Map(held.changes.map((change) => [change.seq, change]));
  const aside = new Map(held.aside.map((row) => [row.id, row]));
  const lists = new Map(held.lists.map((row) => [row.key, row]));

  const deleteSeqs = new Set<number>();
  const asidePuts = new Map<string, Aside>();
  const deleteAsideIds = new Set<string>();
  const touchedLists = new Set<string>();
  const touchedQueue = new Set<number>();

  function listFor(key: string): ListFull | undefined {
    const row = lists.get(key);
    if (!row) return undefined;
    if (!touchedLists.has(key)) {
      touchedLists.add(key);
      lists.set(key, { ...row, mark: '', full: { ...row.full, open: [...row.full.open], closed: [...row.full.closed] } });
    }
    return lists.get(key)!.full;
  }

  /** The key a `make` was answered under, kept beside the list so a todo's address can follow it once its `key` is rewritten (HA-3028). */
  function recordMade(listKey: string, id: string, realKey: string) {
    const row = lists.get(listKey);
    if (!row) return;
    lists.set(listKey, { ...row, madeKeys: { ...row.madeKeys, [id]: realKey } });
  }

  function rewrite(from: string, to: string) {
    for (const [seq, change] of queue) {
      const next = renamed(change, from, to);
      if (next !== change) {
        queue.set(seq, next);
        touchedQueue.add(seq);
      }
    }
    for (const [id, row] of aside) {
      const next = renamed(row.change, from, to);
      if (next !== row.change) {
        const updated: Aside = { ...row, change: next };
        aside.set(id, updated);
        asidePuts.set(id, updated);
      }
    }
  }

  function asideDependentsOf(madeId: string) {
    for (const [seq, change] of [...queue]) {
      // Gone already, set aside by the recursion below.
      if (!queue.has(seq) || !namesAsOwn(change, madeId)) continue;
      queue.delete(seq);
      deleteSeqs.add(seq);
      touchedQueue.delete(seq);
      const row: Aside = { id: change.id, seq: change.seq, change, why: { kind: 'refused', reason: NEVER_MADE }, at: now };
      aside.set(row.id, row);
      asidePuts.set(row.id, row);
      // A split's second never made is a todo that never was: whatever names it goes the same way.
      if (change.kind === 'make') asideDependentsOf(change.id);
    }
  }

  /**
   * A newer clash on a field answers an older one on the same todo: the older
   * question is no longer the person's to answer (HA-3060). Fields the older
   * row holds that the newer does not stay as they were.
   */
  function foldEarlierClashes(todo: string, fields: ClashField[]) {
    for (const [id, row] of [...aside]) {
      if (row.why.kind !== 'clash' || todoOf(row.change) !== todo) continue;

      let next: Aside | null = row;
      for (const field of fields) {
        if (next && next.why.kind === 'clash' && next.why.held.some((one) => one.field === field)) next = withoutField(next, field);
      }
      if (next === row) continue;

      if (next) {
        aside.set(id, next);
        asidePuts.set(id, next);
      } else {
        aside.delete(id);
        asidePuts.delete(id);
        deleteAsideIds.add(id);
      }
    }
  }

  for (const original of batch) {
    const current = queue.get(original.seq);
    // Already resolved, by a cascade from an earlier change in this walk refusing the make it named.
    if (!current) continue;

    const result = byId.get(current.id.toLowerCase());
    if (!result || !KNOWN_OUTCOMES.has(result.outcome)) break;

    const settled = () => {
      queue.delete(current.seq);
      deleteSeqs.add(current.seq);
      touchedQueue.delete(current.seq);
    };

    if (result.outcome === 'written' || result.outcome === 'already_written') {
      settled();
      write(listFor, recordMade, current, result, held.owner);
      if (current.kind === 'make' && result.key) rewrite(current.id, result.key);
      continue;
    }

    if (result.outcome === 'clash') {
      settled();
      const [applied, trimmed] = split(current, result.held ?? []);
      if (applied) write(listFor, recordMade, applied, result, held.owner);
      const todo = todoOf(current);
      if (todo !== null) foldEarlierClashes(todo, (result.held ?? []).map((one) => one.field as ClashField));
      const row: Aside = { id: current.id, seq: current.seq, change: trimmed, why: { kind: 'clash', held: result.held ?? [] }, at: now };
      aside.set(row.id, row);
      asidePuts.set(row.id, row);
      continue;
    }

    // refused
    settled();
    const row: Aside = { id: current.id, seq: current.seq, change: current, why: { kind: 'refused', reason: result.reason ?? '' }, at: now };
    asidePuts.set(row.id, row);
    if (current.kind === 'make') asideDependentsOf(current.id);
  }

  return {
    deleteSeqs: [...deleteSeqs],
    deleteAsideIds: [...deleteAsideIds],
    aside: [...asidePuts.values()],
    lists: [...touchedLists].map((key) => lists.get(key)!),
    changes: [...touchedQueue].map((seq) => queue.get(seq)!),
  };
}

/** Lays a written or already-written change on the stored list, then fixes up what the overlay only guesses at before it is sent. */
function write(
  listFor: (key: string) => ListFull | undefined,
  recordMade: (listKey: string, id: string, realKey: string) => void,
  change: QueuedChange,
  result: ChangeResult,
  owner: Owner | undefined,
) {
  const full = listFor(change.list);
  if (!full) return; // The copy lacks this list: the change still leaves the queue.

  apply(full, change, owner);
  if (change.kind === 'wait') checked(full, change.todo, change.ticket);
  if (change.kind === 'make' && result.key) {
    madeKey(full, change.id, result.key);
    recordMade(change.list, change.id, result.key);
  }
  if (change.kind === 'file' && result.key) filed(full, change, result.key);
}

/** Hatch took the wait, so the key a todo named with no signal has been seen after all. */
function checked(full: ListFull, todo: string, ticketKey: string) {
  const patch = (row: TodoFull): TodoFull => {
    if (row.key !== todo || !row.tickets?.some((ticket) => ticket.unchecked)) return row;
    return {
      ...row,
      tickets: row.tickets.map((ticket) => {
        if (!ticket.unchecked || ticket.key.toLowerCase() !== ticketKey.toLowerCase()) return ticket;
        const { unchecked, ...rest } = ticket;
        void unchecked;
        return rest;
      }),
    };
  };
  full.open = full.open.map(patch);
  full.closed = full.closed.map(patch);
}

/** The todo `apply` made under the change's own id now has its real key, and is no longer `madeHere`. */
function madeKey(full: ListFull, id: string, key: string) {
  full.open = full.open.map((todo) => {
    if (todo.key !== id) return todo;
    const { madeHere, ...rest } = todo as ShownTodo;
    void madeHere;
    return { ...rest, key };
  });
}

/**
 * The todo filed carries the new ticket's key, not the phone's guess at it, with the title the ticket was filed
 * under, and still waits on it: `waits` keeps it in the fold once `filing` is gone. It no longer needs a ticket.
 * The column is empty until the next refresh tells the phone.
 */
function filed(full: ListFull, change: Extract<QueuedChange, { kind: 'file' }>, ticketKey: string) {
  const patch = (row: TodoFull): TodoFull => {
    if (row.key !== change.todo) return row;
    const { filing, ...rest } = row as ShownTodo;
    void filing;
    const have = rest.tickets ?? [];
    if (have.some((ticket) => ticket.key === ticketKey)) return { ...rest, needsTicket: false, tickets: have };
    return {
      ...rest,
      needsTicket: false,
      tickets: [...have, { key: ticketKey, title: change.title ?? row.title, column: '', landed: false, waits: true, linked: true }],
    };
  };
  full.open = full.open.map(patch);
  full.closed = full.closed.map(patch);
}

/**
 * `applied` is `change` with the held fields left out, to write the rest; null
 * where nothing is left to write. `trimmed` is `change` with only the held
 * fields, to keep laid over the copy; the whole change for a `state`, which
 * holds nothing else.
 */
function split(change: QueuedChange, held: HeldField[]): [QueuedChange | null, QueuedChange] {
  if (change.kind !== 'edit') return [null, change];

  const names = new Set(held.map((field) => field.field));
  const entries = Object.entries(change.fields);
  const notHeld = Object.fromEntries(entries.filter(([field]) => !names.has(field)));
  const heldOnly = Object.fromEntries(entries.filter(([field]) => names.has(field)));

  return [
    Object.keys(notHeld).length > 0 ? ({ ...change, fields: notHeld } as QueuedChange) : null,
    { ...change, fields: heldOnly } as QueuedChange,
  ];
}
