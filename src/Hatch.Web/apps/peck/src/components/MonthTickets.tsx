import { useMonthTickets } from '../lib/useMonthTickets';
import { briefFileName, briefMarkdown, briefMonthWords, briefText, hiddenWords } from '../lib/ticketBrief';
import { saveText } from '../lib/saveText';
import type { MonthTicket } from '../keep/monthTickets';
import { CopyAsText } from './CopyAsText';
import { ticketHref } from './TicketChips';

/** The address the page is open at, which the downloaded brief's links are made from. */
const pageOrigin = (): string => globalThis.location?.origin ?? '';

/**
 * **Download**: saves the brief as a markdown file, each ticket a link to the board at `origin`. It makes no call, so
 * it works with no signal once the month has been read. `origin` is a prop so a test can set it.
 */
export function DownloadBrief({ month, tickets, hidden, origin }: { month: string; tickets: readonly MonthTicket[]; hidden: number; origin: string }) {
  return (
    <button type="button" className="peck-button peck-button--quiet peck-month-tickets-download" onClick={() => saveText(briefMarkdown({ month, tickets, hidden, origin }), briefFileName(month))}>
      Download
    </button>
  );
}

/** What the section says where it has nothing to list: the sentence for the state, and Try again where there is a read to make again. */
function Waiting({ state, onRetry }: { state: 'no-signal' | 'failed' | 'signed-out'; onRetry: () => void }) {
  if (state === 'signed-out') return <p className="peck-month-tickets-sentence">Sign in to read your tickets.</p>;
  return (
    <>
      <p className="peck-month-tickets-sentence" role="alert">
        {state === 'no-signal' ? 'Tickets need signal. It reads again when signal returns.' : 'Couldn’t read your tickets.'}
      </p>
      <button type="button" className="peck-button" onClick={onRetry}>
        Try again
      </button>
    </>
  );
}

/**
 * The tickets the month's sessions name, one line each: key, title and column, each opening the ticket on the board.
 * **Copy as text** and **Download** give the same brief, plain text and markdown; neither carries hours. A ticket the
 * person may not see is not named: it is counted in the sentence that ends the brief.
 */
export function MonthTicketsList({ month, tickets, hidden, origin }: { month: string; tickets: readonly MonthTicket[]; hidden: number; origin: string }) {
  if (tickets.length === 0 && hidden === 0) {
    return <p className="peck-month-tickets-sentence">No ticket was named in {briefMonthWords(month)}.</p>;
  }

  return (
    <>
      <ul className="peck-month-tickets-list">
        {tickets.map((ticket) => (
          <li key={ticket.key}>
            <a className="peck-month-ticket" href={ticketHref(ticket.key)} target="_blank" rel="noopener noreferrer">
              <span className="peck-count">{ticket.key}</span>
              <span className="peck-month-ticket-title">{ticket.title}</span>
              {ticket.column !== '' && <span className="peck-month-ticket-column">{ticket.column}</span>}
            </a>
          </li>
        ))}
      </ul>
      {hidden > 0 && <p className="peck-month-tickets-hidden">{hiddenWords(hidden)}</p>}
      {tickets.length > 0 && (
        <div className="peck-month-tickets-actions">
          <CopyAsText text={briefText({ month, tickets, hidden })} what="brief" />
          <DownloadBrief month={month} tickets={tickets} hidden={hidden} origin={origin} />
        </div>
      )}
    </>
  );
}

/**
 * **Tickets**, under the month's sessions in the list and in the calendar alike. `month` is `2026-11`. It reads its
 * own answer, so it needs signal; a month drawn stays drawn through a read that brings nothing back.
 */
export function MonthTickets({ month, offsetMinutes }: { month: string; offsetMinutes: number }) {
  const { state, retry } = useMonthTickets({ month, offsetMinutes });

  return (
    <section className="peck-month-tickets" aria-label="Tickets">
      <h2 className="peck-month-tickets-head">Tickets</h2>
      {state.kind === 'loading' ? (
        <p className="peck-month-tickets-sentence" role="status">
          Reading your tickets…
        </p>
      ) : state.kind === 'ready' ? (
        <MonthTicketsList month={month} tickets={state.tickets} hidden={state.hidden} origin={pageOrigin()} />
      ) : (
        <Waiting state={state.kind} onRetry={retry} />
      )}
    </section>
  );
}
