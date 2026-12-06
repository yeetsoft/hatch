export interface NeedsTicketFieldProps {
  /** The value shown: a queued flip is seen at once, so a second tap flips it back. */
  needsTicket: boolean;
  /** Saves `{ needsTicket: { to } }`: always the opposite of what is shown, never the value already held. */
  onSave: (to: boolean) => void;
}

/**
 * Whether the todo needs a ticket, as a yes-or-no a tap flips. It only marks
 * the todo: nothing here files a ticket.
 */
export function NeedsTicketField({ needsTicket, onSave }: NeedsTicketFieldProps) {
  const words = needsTicket ? 'Yes' : 'No';
  return (
    <button
      type="button"
      className="peck-field-button"
      aria-pressed={needsTicket}
      aria-label={`Needs a ticket: ${words.toLowerCase()}. Change`}
      onClick={() => onSave(!needsTicket)}
    >
      {words}
    </button>
  );
}
