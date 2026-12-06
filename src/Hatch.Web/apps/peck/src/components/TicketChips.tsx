import type { TodoTicket } from '../keep/types';
import { formatTime } from '../lib/formatTime';

/** For a todo with a ticket asked for and not yet filed. */
export function FilingChip() {
  return <span className="peck-chip peck-chip--filing">Ticket files when you land</span>;
}

/** What stands where a ticket's key would: the key, or - where the reader may not see it - that it is out of scope. */
export const OUTSIDE_SCOPE = 'outside your scope';

/**
 * Where a ticket stands, in words: its column, or "landed" where the reader may
 * not see it and it has. An empty column says nothing - a ticket just filed has
 * none until the next refresh.
 */
export function standingWords(ticket: TodoTicket): string {
  if (ticket.key === '') return ticket.landed ? 'landed' : '';
  return ticket.column;
}

/**
 * The first ticket a todo is tied to: its key and column, and `+N` for the
 * `more` there are after it. A ticket the reader may not see reads "outside
 * your scope" for the key, and "landed" if it has. With no signal the column may
 * have moved since, so it says when it was last heard: `asOf` is the list's
 * `answeredAt`.
 */
export function LinkedTicketChip({
  ticket,
  more = 0,
  asOf,
  noSignal,
  zone,
}: {
  ticket: TodoTicket;
  /** How many more tickets the todo names after this one. */
  more?: number;
  asOf: number;
  noSignal: boolean;
  zone?: string;
}) {
  const words = standingWords(ticket);
  return (
    <span className="peck-chip">
      {ticket.key === '' ? OUTSIDE_SCOPE : <span className="peck-count">{ticket.key}</span>}
      {words !== '' && <> · {words}</>}
      {more > 0 && (
        <>
          {' '}
          <span className="peck-count" aria-hidden="true">
            +{more}
          </span>
          <span className="peck-sr-only"> and {more} more</span>
        </>
      )}
      {noSignal && (
        <>
          {' '}
          · as of <span className="peck-count">{formatTime(asOf, zone)}</span>
        </>
      )}
    </span>
  );
}

/** The chip for a todo, or nothing where it names no ticket. */
export function TicketChip({ tickets, asOf, noSignal, zone }: { tickets: readonly TodoTicket[]; asOf: number; noSignal: boolean; zone?: string }) {
  if (tickets.length === 0) return null;
  return <LinkedTicketChip ticket={tickets[0]} more={tickets.length - 1} asOf={asOf} noSignal={noSignal} zone={zone} />;
}

/** Where a ticket is on the board: the address of its page there, the same origin Peck is served from. */
export const ticketHref = (key: string): string => `/issues/${encodeURIComponent(key)}`;

/**
 * One ticket a todo is tied to, on the todo's page: the key as a link to the
 * ticket on the board (a new tab), the column, and the title. Nothing on it
 * changes anything. A ticket the reader may not see has no link and no title,
 * and says "outside your scope" where its key would be. With no signal it says
 * when it was last heard, as the chip does.
 */
export function TicketCard({ ticket, asOf, noSignal, zone }: { ticket: TodoTicket; asOf: number; noSignal: boolean; zone?: string }) {
  const words = standingWords(ticket);
  const hidden = ticket.key === '';
  return (
    <li className="peck-ticket-card">
      <p className="peck-ticket-card-head">
        {hidden ? (
          <span className="peck-ticket-card-key">{OUTSIDE_SCOPE}</span>
        ) : (
          <a className="peck-ticket-card-key peck-count" href={ticketHref(ticket.key)} target="_blank" rel="noopener noreferrer">
            {ticket.key}
          </a>
        )}
        {words !== '' && <span className="peck-pill">{words}</span>}
      </p>
      {!hidden && ticket.title !== '' && <p className="peck-ticket-card-title">{ticket.title}</p>}
      {noSignal && (
        <p className="peck-ticket-card-asof">
          as of <span className="peck-count">{formatTime(asOf, zone)}</span>
        </p>
      )}
    </li>
  );
}
