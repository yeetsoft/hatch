export interface ClientReportFieldProps {
  /** The value shown: a queued flip is seen at once, so a second tap flips it back. */
  leftOut: boolean;
  /** Saves `{ leftOutOfReport: { to } }`: always the opposite of what is shown, never the value already held. */
  onSave: (to: boolean) => void;
}

/**
 * Whether the client's report names the todo, as a flag a tap flips. It hides
 * nothing from the list: everybody in the list still sees the todo.
 */
export function ClientReportField({ leftOut, onSave }: ClientReportFieldProps) {
  return (
    <button
      type="button"
      className="peck-field-button"
      aria-pressed={leftOut}
      aria-label={leftOut ? "Client's report: left out. Include it" : "Client's report: included. Leave it out"}
      onClick={() => onSave(!leftOut)}
    >
      {leftOut ? 'Left out' : 'Included'}
    </button>
  );
}
