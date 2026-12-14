import type { ChangeInput } from '../keep';
import type { FoundTicket } from '../keep/findTickets';
import type { TodoTicket } from '../keep/types';

/** What the sheet says where signal is gone: Peck cannot search, but a whole key still works. */
export const NO_SEARCH_WORDS = 'No signal, so Peck cannot search. Type a whole ticket key to wait on it.';
/** What the sheet says where signal is gone and it was opened to name a ticket in a note: there is no unchecked key to offer, so the person types it. */
export const NO_SEARCH_NAME_WORDS = 'No signal, so Peck cannot search. Type the key into the note yourself.';
export const SEARCHING_WORDS = 'Searching';
export const NO_MATCH_WORDS = 'No ticket matches';
export const SEARCH_FAILED_WORDS = 'Peck could not search just now. Try again.';

const KEY = /^[A-Za-z][A-Za-z0-9]*-\d+$/;

/** The key `text` is, upper-cased, or null where it is not a whole ticket key. */
export function asKey(text: string): string | null {
  const trimmed = text.trim();
  return KEY.test(trimmed) ? trimmed.toUpperCase() : null;
}

/** One row the sheet draws. `unchecked` is a key named with no signal: Hatch has not seen it. */
export type Choice = FoundTicket & { unchecked?: true };

/** What the search has answered for what is typed: nothing yet, tickets, or why not. */
export type Found = { kind: 'idle' } | { kind: 'searching' } | { kind: 'ok'; tickets: readonly FoundTicket[] } | { kind: 'no-signal' } | { kind: 'failed' };

/** What the sheet is for: `wait` is a todo's Wait on it, `name` is a ticket written into a note or a purpose. */
export type SheetUse = 'wait' | 'name';

/**
 * The rows to draw and the one line to say, for what is typed. To `wait`: found tickets less those the todo
 * already waits on; with no signal, only a whole key typed in, offered unchecked. To `name`: every found ticket,
 * landed or not, and with no signal nothing at all - the person types the key into the note. Pure, so every
 * state can be read without the sheet.
 */
export function choices({
  typed,
  found,
  signal,
  waitsOn,
  use = 'wait',
}: {
  typed: string;
  found: Found;
  signal: boolean;
  waitsOn: readonly string[];
  use?: SheetUse;
}): { rows: Choice[]; line: string } {
  const taken = new Set(use === 'name' ? [] : waitsOn.map((key) => key.toUpperCase()));
  const key = asKey(typed);

  // A search that could not reach Hatch is no signal, whatever the browser says.
  if (!signal || found.kind === 'no-signal') {
    if (use === 'name') return { rows: [], line: NO_SEARCH_NAME_WORDS };
    const rows: Choice[] = key !== null && !taken.has(key) ? [{ key, title: '', column: '', unchecked: true }] : [];
    return { rows, line: NO_SEARCH_WORDS };
  }

  if (typed.trim() === '' || found.kind === 'idle') return { rows: [], line: '' };
  if (found.kind === 'searching') return { rows: [], line: SEARCHING_WORDS };
  if (found.kind === 'failed') return { rows: [], line: SEARCH_FAILED_WORDS };

  const rows = found.tickets.filter((ticket) => !taken.has(ticket.key.toUpperCase()));
  return { rows, line: rows.length === 0 ? NO_MATCH_WORDS : '' };
}

/** The accessible name of a row: what choosing it does, and the ticket it names. */
export function choiceLabel(choice: Choice, use: SheetUse = 'wait'): string {
  if (use === 'name') return `Add ${[choice.key, choice.title, choice.column].filter((part) => part !== '').join(', ')}`;
  if (choice.unchecked) return `Wait on ${choice.key}, checked when signal returns`;
  return `Wait on ${[choice.key, choice.title, choice.column].filter((part) => part !== '').join(', ')}`;
}

/** The ticket chosen: `unchecked` where it is a key typed in with no signal, which has no title or column yet. */
export type PickedTicket = Choice;

/** The keys a todo already waits on, which the sheet does not offer again. */
export const waitingOn = (tickets: readonly TodoTicket[] | undefined): string[] => (tickets ?? []).filter((ticket) => ticket.waits && ticket.key !== '').map((ticket) => ticket.key);

/** The change that makes `todo` wait on `picked`. An unchecked key carries no `shown`, so the screens say it is checked when signal returns. */
export function waitChange(todo: string, picked: PickedTicket): ChangeInput {
  return picked.unchecked ? { kind: 'wait', todo, ticket: picked.key } : { kind: 'wait', todo, ticket: picked.key, shown: { title: picked.title, column: picked.column } };
}
