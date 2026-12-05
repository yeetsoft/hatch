import type { TodoFull } from '../keep/types';
import { formatTime } from '../lib/formatTime';

/** For a todo with a ticket asked for and not yet filed. */
export function FilingChip() {
  return <span className="peck-chip peck-chip--filing">Ticket files when you land</span>;
}

/**
 * The ticket a todo is linked to: its key and column. With no signal the column
 * may have moved since, so it says when it was last heard: `asOf` is the list's
 * `answeredAt`.
 */
export function LinkedTicketChip({
  ticket,
  asOf,
  noSignal,
  zone,
}: {
  ticket: NonNullable<TodoFull['linkedTicket']>;
  asOf: number;
  noSignal: boolean;
  zone?: string;
}) {
  return (
    <span className="peck-chip">
      <span className="peck-count">{ticket.key}</span> · {ticket.column}
      {noSignal && (
        <>
          {' '}
          · as of <span className="peck-count">{formatTime(asOf, zone)}</span>
        </>
      )}
    </span>
  );
}
