import { useRef, useState, type FormEvent } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { signInHref } from '@hatch/ui/signIn';
import { keep } from '../keep';
import type { TimeSession } from '../keep/timeMonth';
import { newId } from '../keep/uuid';
import type { WorkOutcome } from '../keep/workSession';
import { hoursMinutes, toLocalInput } from '../lib/clockTime';
import { outcomeSentence } from '../lib/clockWords';
import { formatTime } from '../lib/formatTime';
import { deleteSessionQuestion, entriesByTime, mergeNotes } from '../lib/noteList';
import { dayWords } from '../lib/reportPeriod';
import { changeOf, editOf, refusalField, UNTOUCHED, type Field, type Typed } from '../lib/sessionEdit';
import { timePath } from '../lib/route';
import { exactWords, hoursWords, hundredths } from '../lib/timeMonth';
import { useNow } from '../lib/useNow';
import { go, goBack, replace } from '../lib/useRoute';
import { useWorkSessionPage } from '../lib/useWorkSessionPage';
import { NoteForm } from './NoteForm';
import { NoteRow } from './NoteRow';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { HatchEntry } from './HatchEntry';
import { SessionFocus } from './SessionFocus';
import { StatusStrip } from './StatusStrip';
import { SessionTickets } from './TicketChips';
import { TicketButton } from './TicketButton';
import { TodoLineRow } from './TodoLineRow';

const shortDay = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });

/** The day a moment falls on, in the phone's own zone: `2026-12-05`. */
const localDay = (at: number): string => toLocalInput(new Date(at)).slice(0, 10);

/** A note's time as the page words it: a clock time, with a date where it was not made on the day its session began. */
const noteLabel = (at: number, started: number): string => (localDay(at) === localDay(started) ? formatTime(at) : `${shortDay.format(at)} ${formatTime(at)}`);

/**
 * The fields of one session and **Save**. A box that has not been typed in follows the session as Hatch holds it, so a
 * clock-out made in the bar shows at once; one that has is kept, through a refusal and through a read. **Length** is
 * the span as typed; **Hours** is what Hatch last saved, rounded as the person's own step says, which Peck does not
 * redo.
 */
export function SessionFields({ session, now, onSaved }: { session: TimeSession; now: Date; onSaved: (session: TimeSession) => void }) {
  const running = session.endedAt === null;
  const [view, setView] = useState<{ typed: Typed; busy: boolean; refusal: { field: Field; sentence: string } | null; saved: boolean }>({
    typed: UNTOUCHED,
    busy: false,
    refusal: null,
    saved: false,
  });
  const { typed, busy, refusal, saved } = view;
  const edit = editOf(session, typed, now.getTime());
  const purpose = useRef<HTMLInputElement>(null);

  // Typing is the person's, so a refusal or a "Saved." that was about an earlier change goes.
  const type = (next: Partial<Typed>) => setView((was) => ({ ...was, typed: { ...was.typed, ...next }, refusal: null, saved: false }));

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!edit.changed || !edit.sendable || busy) return;
    setView({ ...view, busy: true, refusal: null, saved: false });

    const outcome = await keep.saveSession(session.id, changeOf(edit)).catch((): { kind: 'failed' } => ({ kind: 'failed' }));
    if (outcome.kind === 'ok') {
      setView({ typed: UNTOUCHED, busy: false, refusal: null, saved: true });
      onSaved(outcome.session);
      return;
    }
    // Nothing typed is cleared.
    setView((was) => ({ ...was, busy: false, refusal: { field: refusalField(edit), sentence: outcomeSentence('session', outcome) ?? '' } }));
  }

  const sentenceFor = (field: Field) =>
    refusal?.field === field ? (
      <p role="alert" className="peck-session-sentence">
        {refusal.sentence}
      </p>
    ) : null;

  return (
    <form className="peck-card peck-session-form" onSubmit={(event) => void save(event)}>
      <div className="peck-session-field">
        <label htmlFor="peck-session-start">Start</label>
        <input id="peck-session-start" className="peck-session-input" type="datetime-local" required value={edit.start} readOnly={busy} onChange={(event) => type({ start: event.target.value })} />
        {sentenceFor('start')}
      </div>

      <div className="peck-session-field">
        {running ? (
          <>
            <span className="peck-label">End</span>
            <p className="peck-session-fixed">
              Running. Its end is set by <strong>Clock out</strong>.
            </p>
          </>
        ) : (
          <>
            <label htmlFor="peck-session-end">End</label>
            <input id="peck-session-end" className="peck-session-input" type="datetime-local" required value={edit.end} readOnly={busy} onChange={(event) => type({ end: event.target.value })} />
          </>
        )}
        {sentenceFor('end')}
      </div>

      <dl className="peck-session-facts">
        <div>
          <dt>{running ? 'Length so far' : 'Length'}</dt>
          <dd className="peck-count" data-testid="session-length">
            {edit.span === null ? '' : exactWords(edit.span)}
          </dd>
        </div>
        {!running && (
          <div>
            <dt>Hours</dt>
            <dd className="peck-count" data-testid="session-hours">
              {hoursWords(hundredths(session))} h
            </dd>
          </div>
        )}
      </dl>

      <div className="peck-session-field">
        <label htmlFor="peck-session-purpose">What was it for?</label>
        <input id="peck-session-purpose" ref={purpose} className="peck-session-input" type="text" maxLength={300} value={edit.purpose} readOnly={busy} onChange={(event) => type({ purpose: event.target.value })} />
        <div className="peck-ticket-row">
          <TicketButton box={() => purpose.current} disabled={busy} label="Ticket for the purpose" onInsert={(next) => type({ purpose: next })} />
        </div>
        {sentenceFor('purpose')}
      </div>

      <div className="peck-note-actions">
        <button type="submit" className="peck-button" disabled={!edit.changed || !edit.sendable || busy}>
          Save
        </button>
        {saved && (
          <span className="peck-muted" role="status">
            Saved.
          </span>
        )}
      </div>
    </form>
  );
}

/** **Delete session**: asks once, saying how many notes go with it, then leaves for the Time page. */
export function DeleteSession({ session, month }: { session: TimeSession; month: string }) {
  const [view, setView] = useState<{ asking: boolean; busy: boolean; sentence: string | null }>({ asking: false, busy: false, sentence: null });
  async function remove() {
    if (view.busy) return;
    setView({ ...view, busy: true, sentence: null });
    const outcome = await keep.deleteSession(session.id).catch((): WorkOutcome => ({ kind: 'failed' }));
    const said = outcomeSentence('remove', outcome);
    if (said === null) {
      replace(timePath(month));
      return;
    }
    setView({ ...view, busy: false, sentence: said });
  }

  if (!view.asking) {
    return (
      <button type="button" className="peck-button peck-button--quiet peck-session-delete" onClick={() => setView({ ...view, asking: true })}>
        Delete session
      </button>
    );
  }

  return (
    <section className="peck-card peck-session-confirm" aria-label="Delete this session">
      <p>{deleteSessionQuestion(session.notes, session.lines)}</p>
      <div className="peck-note-actions">
        <button type="button" className="peck-button" disabled={view.busy} onClick={() => void remove()}>
          Delete
        </button>
        <button type="button" className="peck-button peck-button--quiet" disabled={view.busy} onClick={() => setView({ asking: false, busy: false, sentence: null })}>
          Keep
        </button>
      </div>
      {view.sentence !== null && (
        <p role="alert" className="peck-session-sentence">
          {view.sentence}
        </p>
      )}
    </section>
  );
}

/** The session's notes and todo lines, oldest first, a note with **Edit** and **Delete**, a line with **Delete** only, and **Add a note** at a time the person picks. */
export function SessionNotes({ session, now, onChanged }: { session: TimeSession; now: Date; onChanged: (session: TimeSession) => void }) {
  // One id for as long as the form is open: a save sent again after a lost answer writes no second note.
  const [add, setAdd] = useState<{ adding: boolean; id: string }>(() => ({ adding: false, id: newId() }));
  const { adding, id: addId } = add;
  const bounds = { start: session.startedAt, end: session.endedAt };

  // The session as the page holds it now: a read that comes back after another change takes only the tickets, never the notes it began with.
  const latest = useRef(session);
  latest.current = session;

  // The notes change here at once; the tickets they name are Hatch's to say, so the session is read again for them.
  // A read that fails leaves the chips as they were.
  async function changed(next: TimeSession) {
    onChanged(next);
    const read = await keep.readSession(session.id).catch((): { kind: 'failed' } => ({ kind: 'failed' }));
    if (read.kind === 'ok') onChanged({ ...latest.current, tickets: read.session.tickets });
  }

  return (
    <section className="peck-session-notes" aria-label="Notes">
      <h2 className="peck-session-heading">Notes</h2>
      {session.notes.length === 0 && session.lines.length === 0 && !adding && <p className="peck-muted">No notes.</p>}
      {session.notes.length + session.lines.length > 0 && (
        <ol className="peck-note-list">
          {entriesByTime(session.notes, session.lines).map((entry) =>
            entry.type === 'note' ? (
              <NoteRow
                key={entry.note.id}
                session={session.id}
                note={entry.note}
                label={noteLabel(entry.note.at, session.startedAt)}
                bounds={bounds}
                now={now}
                tickets={session.tickets}
                onChanged={(edited) => void changed({ ...session, notes: mergeNotes(session.notes, [edited]) })}
                onRemoved={(id) => void changed({ ...session, notes: session.notes.filter((one) => one.id !== id) })}
              />
            ) : (
              <TodoLineRow
                key={entry.line.id}
                line={entry.line}
                label={noteLabel(entry.line.at, session.startedAt)}
                session={session.id}
                onRemoved={(id) => onChanged({ ...session, lines: session.lines.filter((one) => one.id !== id) })}
              />
            ),
          )}
        </ol>
      )}
      {adding ? (
        <NoteForm
          heading="Add a note"
          text=""
          at={session.endedAt ?? now.getTime()}
          min={session.startedAt}
          max={session.endedAt ?? now.getTime()}
          save={async ({ text, at }) => {
            const outcome = await keep.addNoteAt(session.id, { id: addId, text, at: at.toISOString() });
            if (outcome.kind !== 'ok') return outcomeSentence('note', outcome);
            void changed({ ...session, notes: mergeNotes(session.notes, [outcome.note]) });
            setAdd({ adding: false, id: newId() });
            return null;
          }}
          onCancel={() => setAdd({ ...add, adding: false })}
        />
      ) : (
        <button type="button" className="peck-button peck-button--quiet" onClick={() => setAdd({ ...add, adding: true })}>
          Add a note
        </button>
      )}
    </section>
  );
}

/** What the page says where it has no session to draw. */
function Waiting({ kind, onRetry }: { kind: 'loading' | 'missing' | 'no-signal' | 'signed-out' | 'failed'; onRetry: () => void }) {
  if (kind === 'loading') {
    return (
      <p className="peck-time-waiting" role="status">
        Reading the session…
      </p>
    );
  }
  if (kind === 'missing') {
    return (
      <>
        <p className="peck-time-waiting" role="alert">
          Hatch has no such session. It may have been deleted.
        </p>
        <button type="button" className="peck-button" onClick={() => go(timePath())}>
          Back to Time
        </button>
      </>
    );
  }
  if (kind === 'signed-out') {
    return (
      <>
        <p className="peck-time-waiting" role="alert">
          Sign in to read your time.
        </p>
        <a className="peck-button" href={signInHref()}>
          Sign in
        </a>
      </>
    );
  }
  return (
    <>
      <p className="peck-time-waiting" role="alert">
        {kind === 'no-signal' ? 'A session needs signal. It reads again when signal returns.' : 'Couldn’t read the session.'}
      </p>
      <button type="button" className="peck-button" onClick={onRetry}>
        Try again
      </button>
    </>
  );
}

/**
 * `/peck/time/{id}`: one of the person's work sessions, from Hatch, so it needs signal. Its day, start, end, hours and
 * purpose, and each note, can be changed, and the session deleted. A running session's end is set by **Clock out**.
 */
export function SessionScreen({ id }: { id: string }) {
  const now = useNow();
  const { state, retry, replaceSession } = useWorkSessionPage(id);
  const session = state.kind === 'ready' ? state.session : null;
  const month = session === null ? undefined : localDay(session.startedAt).slice(0, 7);

  return (
    <>
      <header className="peck-masthead peck-time-masthead">
        <div className="peck-time-masthead-inner">
          <div className="peck-time-masthead-top">
            <button type="button" className="peck-todo-back" onClick={() => goBack(timePath(month))}>
              ‹ Back
            </button>
            <PeckMark className="peck-mark" size={20} />
            <HatchEntry size={20} />
            <p className="peck-list-masthead-name">Session</p>
          </div>
          <h1>{session === null ? 'Session' : dayWords(localDay(session.startedAt), now)}</h1>
          {session !== null && session.endedAt === null && (
            <p className="peck-time-total peck-count">Running · {hoursMinutes(now.getTime() - session.startedAt)} so far</p>
          )}
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-time-page peck-session-page">
        {session !== null && month !== undefined ? (
          <>
            <SessionFields session={session} now={now} onSaved={replaceSession} />
            <SessionTickets tickets={session.tickets} />
            <SessionFocus session={session} />
            <SessionNotes session={session} now={now} onChanged={replaceSession} />
            <DeleteSession session={session} month={month} />
          </>
        ) : (
          <Waiting kind={state.kind as 'loading' | 'missing' | 'no-signal' | 'signed-out' | 'failed'} onRetry={retry} />
        )}
      </main>
    </>
  );
}
