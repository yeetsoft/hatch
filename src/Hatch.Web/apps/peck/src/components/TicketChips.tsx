import type { TimeTicket } from '../keep/timeMonth';
import type { ShownTodo, TodoTicket } from '../keep/types';
import { formatTime } from '../lib/formatTime';
import { progressOf } from '../lib/ticketProgress';

/** For a todo with a ticket asked for and not yet filed: it files when the change is sent, and the todo waits on it. */
export function FilingChip() {
  return <span className="peck-chip peck-chip--filing">Ticket files when you land</span>;
}

/** Said where a ticket was named with no signal: Hatch has not seen the key, so it has no column yet. */
export const UNCHECKED_WORDS = 'Checked when signal returns';

/** What stands where a ticket's key would: the key, or - where the reader may not see it - that it is out of scope. */
export const OUTSIDE_SCOPE = 'outside your scope';

/**
 * Where a ticket stands, in words: its column, or "landed" where the reader may
 * not see it and it has. An empty column says nothing - a ticket just filed has
 * none until the next refresh.
 */
export function standingWords(ticket: TodoTicket): string {
  if (ticket.unchecked) return UNCHECKED_WORDS;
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

/**
 * The chip for a todo, or nothing where it names no ticket and none is filing. Filing alone is the words; with a
 * ticket already linked, the linked chip and then the words beside it.
 */
export function TicketChip({
  tickets,
  filing,
  asOf,
  noSignal,
  zone,
}: {
  tickets: readonly TodoTicket[];
  filing?: ShownTodo['filing'];
  asOf: number;
  noSignal: boolean;
  zone?: string;
}) {
  if (tickets.length === 0) return filing === undefined ? null : <FilingChip />;
  const linked = <LinkedTicketChip ticket={tickets[0]} more={tickets.length - 1} asOf={asOf} noSignal={noSignal} zone={zone} />;
  if (filing === undefined) return linked;
  return (
    <>
      {linked}
      <FilingChip />
    </>
  );
}

/** Where a ticket is on the board: the address of its page there, the same origin Peck is served from. */
export const ticketHref = (key: string): string => `/issues/${encodeURIComponent(key)}`;

/**
 * How far a ticket has come: one segment for each column the board draws that is
 * not deferred, filled up to the ticket's column. The words are what a screen
 * reader hears - nothing is said by the fill alone - and a ticket on the shelf
 * shows an empty bar and says so. Nothing for a ticket the reader may not see.
 */
export function TicketBar({ ticket }: { ticket: TodoTicket }) {
  const progress = progressOf(ticket);
  if (progress === null) return null;
  return (
    <div className="peck-ticket-bar-row">
      <div className="peck-ticket-bar" role="img" aria-label={progress.words}>
        {Array.from({ length: progress.total }, (_, index) => (
          <span key={index} className={index < progress.filled ? 'peck-ticket-bar-segment peck-ticket-bar-segment--filled' : 'peck-ticket-bar-segment'} />
        ))}
      </div>
      {progress.shelved && (
        <span className="peck-ticket-bar-shelved" aria-hidden="true">
          Shelved
        </span>
      )}
    </div>
  );
}

/** What a todo waiting on a ticket still to be filed shows on its page, beside any ticket it already has: the same words as the chip. */
export function FilingCard() {
  return (
    <li className="peck-ticket-card">
      <p className="peck-ticket-card-head">
        <span className="peck-ticket-card-key">Ticket files when you land</span>
      </p>
    </li>
  );
}

/** What a card says under a ticket the todo waits on. */
export const WAITS_WORDS = 'The todo stays off the list until the ticket lands, then comes back to the inbox.';

/** Which button a card offers: none for a closed todo or a ticket the reader may not see. */
export function ticketAction(ticket: TodoTicket, todoOpen: boolean): 'stop' | 'wait' | null {
  if (!todoOpen || ticket.key === '') return null;
  if (ticket.waits) return 'stop';
  return ticket.landed ? null : 'wait';
}

/**
 * One ticket a todo is tied to, on the todo's page: the key as a link to the
 * ticket on the board (a new tab), the column, and the title. A ticket the
 * reader may not see has no link and no title, and says "outside your scope"
 * where its key would be. With no signal it says when it was last heard, as the
 * chip does.
 *
 * For an open todo it has one button, where the ticket has a key: **Stop
 * waiting** if the todo waits on it, **Wait on it** if it does not and the
 * ticket has not landed. A done or dropped todo has neither, and nor does a
 * ticket that has landed with no wait on it. Each asks nothing; the change is
 * queued and the page changes at once.
 */
export function TicketCard({
  ticket,
  asOf,
  noSignal,
  zone,
  todoOpen = false,
  tell = '',
  onWait,
  onStopWaiting,
}: {
  ticket: TodoTicket;
  asOf: number;
  noSignal: boolean;
  zone?: string;
  /** Whether the todo is open: a done or dropped todo waits on nothing. */
  todoOpen?: boolean;
  /** What is left to do once the ticket has landed, from `landedCardWords`: "" where nothing is. */
  tell?: string;
  onWait?: () => void;
  onStopWaiting?: () => void;
}) {
  const words = standingWords(ticket);
  const hidden = ticket.key === '';
  const action = ticketAction(ticket, todoOpen);
  const stillWaiting = ticket.waits && !ticket.landed;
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
      <TicketBar ticket={ticket} />
      {noSignal && (
        <p className="peck-ticket-card-asof">
          as of <span className="peck-count">{formatTime(asOf, zone)}</span>
        </p>
      )}
      {todoOpen && stillWaiting && <p className="peck-ticket-card-waits">{WAITS_WORDS}</p>}
      {tell !== '' && <p className="peck-ticket-card-tell">{tell}</p>}
      {action === 'stop' && (
        <button type="button" className="peck-ticket-card-action" onClick={onStopWaiting}>
          Stop waiting<span className="peck-sr-only"> on {ticket.key}</span>
        </button>
      )}
      {action === 'wait' && (
        <button type="button" className="peck-ticket-card-action" onClick={onWait}>
          Wait on it<span className="peck-sr-only">: {ticket.key}</span>
        </button>
      )}
    </li>
  );
}

/** What a screen reader hears for a session's ticket chip: the key, the title, its type and where it stands. */
const sessionTicketName = (ticket: TimeTicket): string =>
  [ticket.key, ticket.title, ticket.type, standingWords({ ...ticket, waits: false })].filter((part) => part !== '').join(', ');

/**
 * The tickets a session's purpose and notes name, as chips in order of first appearance. A ticket the reader
 * can see is a link that opens it on the board in a new tab, showing its key and its column; the title and type
 * are in its name for a screen reader. One the reader may not see is a plain chip reading "outside your scope", and
 * "landed" where it has. Nothing where the session names none.
 */
export function SessionTickets({ tickets }: { tickets: readonly TimeTicket[] }) {
  if (tickets.length === 0) return null;
  return (
    <ul className="peck-session-tickets" aria-label="Tickets">
      {tickets.map((ticket, index) => {
        const words = standingWords({ ...ticket, waits: false });
        return (
          <li key={ticket.key === '' ? `hidden-${index}` : ticket.key}>
            {ticket.key === '' ? (
              <span className="peck-chip">
                {OUTSIDE_SCOPE}
                {words !== '' && <> · {words}</>}
              </span>
            ) : (
              <a className="peck-chip peck-chip--link" href={ticketHref(ticket.key)} target="_blank" rel="noopener noreferrer" aria-label={sessionTicketName(ticket)}>
                <span className="peck-count">{ticket.key}</span>
                {words !== '' && <> · {words}</>}
              </a>
            )}
          </li>
        );
      })}
    </ul>
  );
}
