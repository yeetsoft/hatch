import { useRef, useState, type FormEvent } from 'react';
import { keep } from '../keep';
import { outcomeSentence } from '../lib/clockWords';
import { TicketButton } from './TicketButton';

type View = { value: string; busy: boolean; sentence: string | null; saved: string | null };

/**
 * **What was it for?** on the card that follows **Clock out**: a one-line box and **Save**, for the session that just
 * ended. The line saved stays under the box until the card goes. Needs signal; a refusal shows Hatch's own sentence and
 * keeps what was typed.
 */
export function SessionPurpose({ session }: { session: string }) {
  const [view, setView] = useState<View>({ value: '', busy: false, sentence: null, saved: null });
  const line = useRef<HTMLInputElement>(null);

  async function save(event: FormEvent) {
    event.preventDefault();
    if (view.busy || view.value.trim() === '') return;
    setView({ ...view, busy: true, sentence: null });
    const outcome = await keep.saveSession(session, { purpose: view.value }).catch((): { kind: 'failed' } => ({ kind: 'failed' }));
    if (outcome.kind === 'ok') {
      setView({ value: '', busy: false, sentence: null, saved: outcome.session.purpose });
      return;
    }
    setView({ ...view, busy: false, sentence: outcomeSentence('session', outcome) });
  }

  return (
    <form className="peck-clocked-in-form" onSubmit={(event) => void save(event)}>
      {view.saved !== null && view.saved !== '' && <p className="peck-session-ended-purpose">For: {view.saved}</p>}
      <label>
        <span>What was it for?</span>
        <input ref={line} type="text" maxLength={300} value={view.value} readOnly={view.busy} onChange={(event) => setView({ ...view, value: event.target.value, sentence: null })} />
      </label>
      <div className="peck-clocked-in-actions">
        <TicketButton box={() => line.current} disabled={view.busy} onInsert={(next) => setView((was) => ({ ...was, value: next, sentence: null }))} />
        <button type="submit" className="peck-button" disabled={view.busy || view.value.trim() === ''}>
          Save
        </button>
      </div>
      {view.sentence !== null && (
        <p role="alert" className="peck-clocked-in-sentence">
          {view.sentence}
        </p>
      )}
    </form>
  );
}
