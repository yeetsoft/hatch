import { useEffect, useRef, useState, type FormEvent, type Ref } from 'react';
import { keep } from '../keep';
import { choiceLabel, choices, type Found, type PickedTicket } from '../lib/ticketSearch';
import { useSignal } from '../lib/useSignal';
import { Sheet } from './Sheet';
import { UNCHECKED_WORDS } from './TicketChips';

/** How long the box waits after a keystroke before it searches, so typing a key asks once and not once a letter. */
export const SEARCH_DELAY_MS = 250;

/** What the sheet draws for one state. Pure, so the no-signal line and the whole-key choice can be read without the dialog. */
export function WaitOnItBody({
  typed,
  found,
  signal,
  waitsOn,
  searchRef,
  onType,
  onPick,
}: {
  typed: string;
  found: Found;
  signal: boolean;
  waitsOn: readonly string[];
  searchRef?: Ref<HTMLInputElement>;
  onType?: (value: string) => void;
  onPick?: (ticket: PickedTicket) => void;
}) {
  const { rows, line } = choices({ typed, found, signal, waitsOn });
  const choose = (choice: PickedTicket) => onPick?.(choice);
  return (
    <form
      className="peck-wait-sheet"
      onSubmit={(event: FormEvent) => {
        event.preventDefault();
        if (rows.length > 0) choose(rows[0]);
      }}
    >
      <label className="peck-field">
        <span className="peck-field-label">Ticket key or words</span>
        <input
          ref={searchRef}
          className="peck-input"
          type="search"
          name="ticket"
          autoComplete="off"
          autoCapitalize="off"
          spellCheck={false}
          placeholder="HA-12, or part of a title"
          value={typed}
          onChange={(event) => onType?.(event.target.value)}
        />
      </label>
      <p className="peck-field-note peck-wait-line" role="status">
        {line}
      </p>
      {rows.length > 0 && (
        <ul className="peck-wait-rows">
          {rows.map((row) => (
            <li key={row.key}>
              <button type="button" className="peck-sheet-choice peck-wait-choice" aria-label={choiceLabel(row)} onClick={() => choose(row)}>
                {row.unchecked ? (
                  <>
                    <span className="peck-wait-title">
                      Wait on <span className="peck-count">{row.key}</span>
                    </span>
                    <span className="peck-wait-column">{UNCHECKED_WORDS}</span>
                  </>
                ) : (
                  <>
                    <span className="peck-wait-head">
                      <span className="peck-count">{row.key}</span>
                      {row.column !== '' && <span className="peck-pill">{row.column}</span>}
                    </span>
                    {row.title !== '' && <span className="peck-wait-title">{row.title}</span>}
                  </>
                )}
              </button>
            </li>
          ))}
        </ul>
      )}
    </form>
  );
}

/**
 * The sheet behind a todo's Wait on it: one box, and the tickets it finds by a
 * key or by words in the title. Finding by words needs signal; a whole key
 * typed in is offered without it, and Hatch checks it when signal returns.
 * Choosing a ticket calls `onPick`; the screen queues the wait and shuts the sheet.
 */
export function WaitOnItSheet({ waitsOn, onPick, onClose }: { waitsOn: readonly string[]; onPick: (ticket: PickedTicket) => void; onClose: () => void }) {
  const signal = useSignal();
  const [typed, setTyped] = useState('');
  // What the last search answered, and for which words and which signal: an answer for anything else is not this one.
  const [answer, setAnswer] = useState<{ asked: string; found: Found } | null>(null);
  const search = useRef<HTMLInputElement>(null);

  const wanted = typed.trim();
  const asking = `${signal}:${wanted}`;

  useEffect(() => {
    search.current?.focus();
  }, []);

  useEffect(() => {
    if (!signal || wanted === '') return;
    let live = true;
    const timer = setTimeout(() => {
      void keep.findTickets(wanted).then((result) => {
        // Typed over since: this answer is for words no longer in the box.
        if (!live) return;
        setAnswer({ asked: asking, found: result });
      });
    }, SEARCH_DELAY_MS);
    return () => {
      live = false;
      clearTimeout(timer);
    };
  }, [signal, wanted, asking]);

  let found: Found;
  if (wanted === '') found = { kind: 'idle' };
  else if (answer?.asked === asking) found = answer.found;
  else found = { kind: 'searching' };

  return (
    <Sheet title="Wait on a ticket" onClose={onClose}>
      <WaitOnItBody typed={typed} found={found} signal={signal} waitsOn={waitsOn} searchRef={search} onType={setTyped} onPick={onPick} />
    </Sheet>
  );
}
