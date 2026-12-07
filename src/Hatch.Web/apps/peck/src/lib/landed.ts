import type { ShownTodo, TodoTicket } from '../keep/types';
import { isWaiting, ticketsOf } from './ticketLinks';

/** A todo in the inbox because the ticket it waited on landed (or was shelved), and what its screens say of it. */
export type Landed = {
  /** `shelved` where the ticket stands in a deferred column; `landed` for a terminal one, and for one the reader may not see. */
  kind: 'landed' | 'shelved';
  /** The ticket the todo waited on, first of those it waits on. */
  ticket: TodoTicket;
  /** Whether the reader may not see the ticket: the words give no key, title or column. */
  hidden: boolean;
  /** When it came back, in ms since the epoch: its last `inbox_changed` event, else when it was made. */
  since: number;
};

/** What a hidden ticket's mark says: only that one landed. */
export const HIDDEN_LANDED_WORDS = 'A ticket landed';

const time = (iso: string): number => {
  const ms = Date.parse(iso);
  return Number.isFinite(ms) ? ms : 0;
};

/**
 * Whether a todo is in the inbox because its ticket landed, worked out and never
 * stored: it is open, unplaced, waits on at least one ticket, and none of those
 * waits is still on. So a placed or closed todo, or one whose ticket is reopened,
 * has none, with nothing to undo. A ticket in a deferred column reads `shelved`
 * only where the copy knows the board's columns (`places`); an older copy reads
 * `landed`. A todo on several tickets takes its words from the first it waits on.
 */
export function landedOf(todo: ShownTodo): Landed | null {
  if (todo.state !== 'open' || !todo.inInbox || isWaiting(todo)) return null;

  const ticket = ticketsOf(todo).find((one) => one.waits);
  if (!ticket) return null;

  const hidden = ticket.key === '';
  const shelved = !hidden && typeof ticket.places === 'number' && ticket.places > 0 && ticket.place === 0;
  const changed = todo.events.filter((event) => event.kind === 'inbox_changed').map((event) => time(event.at));
  const since = changed.length > 0 ? Math.max(...changed) : time(todo.createdAt);
  return { kind: shelved ? 'shelved' : 'landed', ticket, hidden, since };
}

/** The mark's words: "Landed: HA-12, Title, Review", "Shelved: HA-12, Title, Parked", or for a hidden ticket "A ticket landed". */
export function landedWords(landed: Landed): string {
  if (landed.hidden) return HIDDEN_LANDED_WORDS;
  const { ticket } = landed;
  const label = landed.kind === 'shelved' ? 'Shelved' : 'Landed';
  return [`${label}: ${ticket.key}`, ticket.title, ticket.column].filter((part) => part.trim() !== '').join(', ');
}

/** The banner's line: "1 ticket landed", "2 tickets landed · 1 shelved". Empty where nothing landed. */
export function landedBannerWords(landed: number, shelved = 0): string {
  if (landed <= 0) return '';
  const line = `${landed} ${landed === 1 ? 'ticket' : 'tickets'} landed`;
  return shelved > 0 ? `${line} · ${shelved} shelved` : line;
}

/**
 * What a card says is left to do once a todo's ticket has landed, or "" where nothing is:
 * tell whoever asked, by name where the todo says who, or that the ticket was shelved.
 * Only for an open todo, and it stays after the todo is placed.
 */
export function landedCardWords(todo: Pick<ShownTodo, 'state' | 'askedBy' | 'tickets' | 'filing'>, ticket: TodoTicket): string {
  if (todo.state !== 'open' || !ticket.waits || !ticket.landed || isWaiting(todo)) return '';
  if (ticket.key !== '' && typeof ticket.places === 'number' && ticket.places > 0 && ticket.place === 0) return 'This ticket was shelved.';
  const name = todo.askedBy?.name.trim();
  return name ? `Tell ${name} it landed.` : 'Tell whoever asked it landed.';
}
