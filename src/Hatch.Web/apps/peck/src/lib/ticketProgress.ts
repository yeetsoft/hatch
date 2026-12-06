import type { TodoTicket } from '../keep/types';

/** How far a ticket has come: what the bar draws, and what a screen reader hears in its place. */
export type TicketProgress = {
  /** How many segments are filled, from the left. */
  filled: number;
  /** How many segments the bar has: one for each column the board draws. */
  total: number;
  /** Whether the ticket stands in a deferred column: the bar is empty and the card says so. */
  shelved: boolean;
  /** The whole of it in words, as in "In Review, 6 of 8" or "Parked, shelved". */
  words: string;
};

/**
 * The bar for a ticket, or `null` where there is none to draw: the reader may not
 * see the ticket, or the copy has no count of the board's columns (one kept before
 * Hatch sent them, or a board with none). A place of `0` is a ticket on the shelf.
 * A place past the last column is the last: the bar never draws more segments
 * than the board has.
 */
export function progressOf(ticket: TodoTicket): TicketProgress | null {
  if (ticket.key === '') return null;
  const total = ticket.places;
  if (typeof total !== 'number' || !Number.isFinite(total) || total <= 0) return null;

  const place = typeof ticket.place === 'number' && Number.isFinite(ticket.place) ? ticket.place : 0;
  const filled = Math.min(Math.max(Math.trunc(place), 0), total);
  const shelved = filled === 0;
  const column = ticket.column.trim();
  const where = shelved ? 'shelved' : `${filled} of ${total}`;
  return { filled, total, shelved, words: column === '' ? where : `${column}, ${where}` };
}
