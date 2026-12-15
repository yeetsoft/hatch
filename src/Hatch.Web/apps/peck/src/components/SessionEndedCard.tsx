import { useState, type FormEvent } from 'react';
import { keep } from '../keep';
import type { WorkOutcome } from '../keep/workSession';
import { chooseEarlierEnd } from '../lib/clockChoice';
import { hoursMinutes } from '../lib/clockTime';
import { outcomeSentence } from '../lib/clockWords';
import { useWorkSession } from '../lib/useWorkSession';
import { SessionPurpose } from './SessionPurpose';

type View = { open: boolean; value: string; sentence: string | null; busy: boolean };

const CLOSED: View = { open: false, value: '', sentence: null, busy: false };

/**
 * Right after **Clock out**: how long the session ran, with **It ended earlier** and **Done**. It stays until
 * **Done**, or until the person clocks in again.
 */
export function SessionEndedCard() {
  const { card } = useWorkSession();
  const [view, setView] = useState<View>(CLOSED);
  if (!card) return null;
  const ended = card;

  async function submit(event: FormEvent) {
    event.preventDefault();
    const chosen = chooseEarlierEnd(view.value, ended.startedAt, new Date());
    if (!chosen.ok) {
      setView({ ...view, sentence: chosen.sentence });
      return;
    }
    setView({ ...view, busy: true, sentence: null });
    const outcome = await keep.moveWorkEnd(chosen.at).catch((): WorkOutcome => ({ kind: 'failed' }));
    const sentence = outcomeSentence('end', outcome);
    setView(sentence === null ? CLOSED : { ...view, busy: false, sentence });
  }

  return (
    <section className="peck-session-ended" aria-label="Session ended">
      <p className="peck-session-ended-title">Clocked out</p>
      <p className="peck-session-ended-length">
        That session ran <span className="peck-count">{hoursMinutes(Date.parse(card.endedAt) - Date.parse(card.startedAt))}</span>.
      </p>

      {view.open && (
        <form className="peck-clocked-in-form" onSubmit={(event) => void submit(event)}>
          <label>
            <span>What time did it end?</span>
            <input type="time" required value={view.value} onChange={(event) => setView({ ...view, value: event.target.value })} />
          </label>
          <div className="peck-clocked-in-actions">
            <button type="submit" className="peck-button" disabled={view.busy || view.value === ''}>
              Move the end
            </button>
            <button type="button" className="peck-button peck-button--quiet" onClick={() => setView(CLOSED)}>
              Cancel
            </button>
          </div>
        </form>
      )}

      {!view.open && <SessionPurpose session={ended.id} />}

      {!view.open && (
        <div className="peck-clocked-in-actions">
          <button type="button" className="peck-button peck-button--quiet" onClick={() => setView({ ...CLOSED, open: true })}>
            It ended earlier
          </button>
          <button type="button" className="peck-button" onClick={() => keep.doneWithSession()}>
            Done
          </button>
        </div>
      )}

      {view.sentence !== null && (
        <p role="alert" className="peck-clocked-in-sentence">
          {view.sentence}
        </p>
      )}
    </section>
  );
}
