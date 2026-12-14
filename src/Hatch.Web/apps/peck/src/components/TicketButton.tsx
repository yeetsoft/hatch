import { useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { insertAtCaret, wontFitWords } from '../lib/ticketKeys';
import type { PickedTicket } from '../lib/ticketSearch';
import { TicketSheet } from './WaitOnItSheet';

/** What `TicketButton` needs from the box it writes into: an `<input>`'s or `<textarea>`'s own shape - both have it
    already - or an adapter built over the shared editor's handle, as `NoteBox`'s wrapper gives it. */
export interface TicketField {
  value: string;
  selectionStart: number | null;
  selectionEnd: number | null;
  maxLength: number;
  focus(): void;
  setSelectionRange(start: number, end: number): void;
}

/**
 * **Ticket**, for a note box or a purpose line: opens the search, and writes the key of the ticket the person picks
 * where the caret was when they pressed it, replacing what was selected. A box with a `maxLength` is never written
 * past it: where the key will not fit, nothing is inserted and a line beside the button says so. `onInsert` is handed
 * the whole new text and where the caret goes, and puts them where the screen keeps its text; the button then gives the
 * box its focus and caret back.
 *
 * The sheet is drawn outside the form the button is in, since the sheet is a form of its own and a submit in it is
 * not the note's.
 */
export function TicketButton({
  box,
  onInsert,
  disabled = false,
  label = 'Ticket',
}: {
  /** The box the key is written into, as it stands now. */
  box: () => TicketField | null;
  onInsert: (text: string, caret: number) => void;
  disabled?: boolean;
  /** Names the box where a page has several, so a reader hears which one the button is for. */
  label?: string;
}) {
  const [open, setOpen] = useState<{ start: number; end: number } | null>(null);
  const [restore, setRestore] = useState<number | null>(null);
  const [said, setSaid] = useState('');

  // After the screen has taken the new text: focus and caret back in the box.
  useEffect(() => {
    if (restore === null) return;
    const field = box();
    if (field !== null) {
      field.focus();
      field.setSelectionRange(restore, restore);
    }
    setRestore(null);
    // `box` is read as the effect runs: it is a new function on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [restore]);

  function press() {
    const field = box();
    if (field === null) return;
    const end = field.selectionEnd ?? field.value.length;
    setSaid('');
    setOpen({ start: field.selectionStart ?? end, end });
  }

  function pick(ticket: PickedTicket) {
    const at = open;
    setOpen(null);
    const field = box();
    if (at === null || field === null) return;
    const limit = field.maxLength >= 0 ? field.maxLength : undefined;
    const next = insertAtCaret(field.value, at.start, at.end, ticket.key, limit);
    if (next === null) {
      setSaid(wontFitWords(limit ?? 0));
      setRestore(at.end);
      return;
    }
    onInsert(next.text, next.caret);
    setRestore(next.caret);
  }

  return (
    <>
      <button type="button" className="peck-button peck-button--quiet peck-ticket-button" aria-label={label} disabled={disabled} onClick={press}>
        Ticket
      </button>
      {said !== '' && (
        <span className="peck-muted peck-ticket-said" role="status">
          {said}
        </span>
      )}
      {open !== null &&
        createPortal(
          // A React event climbs through a portal to the form around the button: the sheet's own submit stops here.
          <div onSubmit={(event) => event.stopPropagation()}>
            <TicketSheet onPick={pick} onClose={() => setOpen(null)} />
          </div>,
          document.body,
        )}
    </>
  );
}
