import { useState, type FormEvent } from 'react';
import { keep } from '../keep';
import type { WorkOutcome } from '../keep/workSession';
import { chooseLateEnd, chooseStart, type Chosen } from '../lib/clockChoice';
import { JUST_STARTED_MS, hoursMinutes, latestEnd, ranOver24Hours, runMs, toLocalInput } from '../lib/clockTime';
import { outcomeSentence, type ClockAction } from '../lib/clockWords';
import { formatTime } from '../lib/formatTime';
import { isPlainClick } from '../lib/plainClick';
import { notePath, timePath } from '../lib/route';
import { go, useRoute } from '../lib/useRoute';
import { useWorkSession } from '../lib/useWorkSession';

type View = {
  /** The form open under the line: when it started, or when it ended where it ran past 24 hours. */
  form: 'start' | 'end' | null;
  /** What the person typed into it. */
  value: string;
  /** Why the last press did nothing, in a sentence. */
  sentence: string | null;
  busy: boolean;
};

const CLOSED: View = { form: null, value: '', sentence: null, busy: false };

/**
 * On every screen while the person is clocked in: **Clocked in**, when it started, how long it has run and
 * **Clock out**, and **What did you just do?**, which opens the note form (not drawn on the form itself). For the first few minutes it also offers **Started earlier?**. It counts from the start the phone
 * holds, so it keeps counting with no signal; the buttons are what need signal, and say so.
 *
 * A session that ran past 24 hours cannot be ended by one press: **Clock out** asks when it ended first.
 */
export function ClockedInBar() {
  const { session, now } = useWorkSession();
  const [view, setView] = useState<View>(CLOSED);
  const route = useRoute();
  if (!session) return null;

  const ran = runMs(session.startedAt, now);
  const fresh = ran < JUST_STARTED_MS;
  const long = ranOver24Hours(session.startedAt, now);
  const asking = view.form === 'end' || (long && view.form !== 'start');

  async function run(action: ClockAction, go: () => Promise<WorkOutcome>) {
    setView({ ...view, busy: true, sentence: null });
    const outcome = await go().catch((): WorkOutcome => ({ kind: 'failed' }));
    const sentence = outcomeSentence(action, outcome);
    // Worked: the bar moves on its own, as the phone's copy changes.
    setView(sentence === null ? CLOSED : { ...view, busy: false, sentence });
  }

  function clockOut() {
    if (long) {
      setView({ ...view, form: 'end', sentence: null });
      return;
    }
    void run('out', () => keep.clockOut());
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (!session) return;
    const chosen: Chosen = view.form === 'start' ? chooseStart(view.value, new Date()) : chooseLateEnd(view.value, session.startedAt, new Date());
    if (!chosen.ok) {
      setView({ ...view, sentence: chosen.sentence });
      return;
    }
    void run(view.form === 'start' ? 'start' : 'out', () => (view.form === 'start' ? keep.moveWorkStart(chosen.at) : keep.clockOut(chosen.at)));
  }

  return (
    <section className="peck-clocked-in" aria-label="Clocked in">
      <a
        className="peck-clocked-in-line"
        href={timePath()}
        onClick={(event) => {
          if (!isPlainClick(event)) return;
          event.preventDefault();
          go(timePath());
        }}
      >
        <span className="peck-clocked-in-words">
          <strong className="peck-clocked-in-title">Clocked in</strong>
          <span className="peck-clocked-in-since">
            {' '}
            since <span className="peck-count">{formatTime(Date.parse(session.startedAt))}</span>
          </span>
        </span>
        <span className="peck-clocked-in-elapsed peck-count">{hoursMinutes(ran)}</span>
      </a>

      {view.form === 'start' && (
        <form className="peck-clocked-in-form" onSubmit={submit}>
          <label>
            <span>What time did you start?</span>
            <input type="time" required value={view.value} onChange={(event) => setView({ ...view, value: event.target.value })} />
          </label>
          <div className="peck-clocked-in-actions">
            <button type="submit" className="peck-button" disabled={view.busy || view.value === ''}>
              Move the start
            </button>
            <button type="button" className="peck-button peck-button--quiet" onClick={() => setView(CLOSED)}>
              Cancel
            </button>
          </div>
        </form>
      )}

      {asking && (
        <form className="peck-clocked-in-form" onSubmit={submit}>
          <p className="peck-muted">You have been clocked in for more than 24 hours. Say when it ended.</p>
          <label>
            <span>When did it end?</span>
            <input
              type="datetime-local"
              required
              min={toLocalInput(new Date(session.startedAt))}
              max={toLocalInput(latestEnd(session.startedAt, now))}
              value={view.value}
              onChange={(event) => setView({ ...view, form: 'end', value: event.target.value })}
            />
          </label>
          <div className="peck-clocked-in-actions">
            <button type="submit" className="peck-button" disabled={view.busy || view.value === ''}>
              Clock out
            </button>
          </div>
        </form>
      )}

      {view.form === null && !asking && (
        <div className="peck-clocked-in-actions">
          {route.kind !== 'note' && (
            <button type="button" className="peck-button peck-button--quiet peck-clocked-in-note" onClick={() => go(notePath())}>
              What did you just do?
            </button>
          )}
          {fresh && (
            <button type="button" className="peck-button peck-button--quiet" disabled={view.busy} onClick={() => setView({ ...CLOSED, form: 'start' })}>
              Started earlier?
            </button>
          )}
          <button type="button" className="peck-button" disabled={view.busy} onClick={clockOut}>
            Clock out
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
