import { useMemo, useState } from 'react';
import { keep } from '../keep';
import type { TimeNote, TimeTicket } from '../keep/timeMonth';
import type { WorkOutcome } from '../keep/workSession';
import { toLocalInput } from '../lib/clockTime';
import { outcomeSentence } from '../lib/clockWords';
import { renderNote } from '../lib/renderNote';
import { NoteForm } from './NoteForm';

/**
 * One note of a session: its time and its text, with **Edit** and **Delete**. **Edit** opens the note's text and time,
 * **Delete** asks once, as deleting a session does, since the text is lost. `bounds` is the session's start and end
 * (`null` where it runs: now); the time stays inside them. Every change is Hatch's and needs signal; `onChanged` and
 * `onRemoved` hand the page the answer so its list moves in place.
 */
export function NoteRow({
  session,
  note,
  label,
  bounds,
  now,
  tickets = [],
  onChanged,
  onRemoved,
  className = 'peck-note',
}: {
  session: string;
  note: TimeNote;
  /** The time as the page words it: a clock time, with a date where the note is not on the day its session began. */
  label: string;
  bounds: { start: number; end: number | null };
  now: Date;
  /** The session's tickets: a key in the note that names one is a link. */
  tickets?: readonly TimeTicket[];
  onChanged: (note: TimeNote) => void;
  onRemoved: (id: string) => void;
  className?: string;
}) {
  const [view, setView] = useState<{ mode: 'view' | 'edit' | 'delete'; busy: boolean; sentence: string | null }>({ mode: 'view', busy: false, sentence: null });
  const { mode, busy, sentence } = view;
  const show = (next: 'view' | 'edit' | 'delete') => setView({ mode: next, busy: false, sentence: null });
  // The same object while the text and the keys are the same: a fresh one may have React write the markup again, which drops a selection.
  const keys = tickets.map((ticket) => ticket.key).join(' ');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const html = useMemo(() => ({ __html: renderNote(note.text, tickets) }), [note.text, keys]);

  async function change(values: { text: string; at: Date }): Promise<string | null> {
    const text = values.text.trim();
    // Only what changed is sent. The time compares by the minute the box holds: a note made at 09:14:37 is not moved by saving its text.
    const sameTime = toLocalInput(values.at) === toLocalInput(new Date(note.at));
    const change = { ...(text !== note.text ? { text } : {}), ...(sameTime ? {} : { at: values.at.toISOString() }) };
    if (Object.keys(change).length === 0) {
      show('view');
      return null;
    }
    const outcome = await keep.changeNote(session, note.id, change);
    if (outcome.kind !== 'ok') return outcomeSentence('note', outcome);
    show('view');
    onChanged({ id: outcome.note.id, at: outcome.note.at, text: outcome.note.text });
    return null;
  }

  async function remove() {
    if (busy) return;
    setView({ ...view, busy: true, sentence: null });
    const outcome = await keep.deleteNote(session, note.id).catch((): WorkOutcome => ({ kind: 'failed' }));
    const said = outcomeSentence('noteRemove', outcome);
    if (said !== null) {
      setView({ mode: 'delete', busy: false, sentence: said });
      return;
    }
    onRemoved(note.id);
  }

  if (mode === 'edit') {
    return (
      <li className={className}>
        <NoteForm
          heading="Change this note"
          text={note.text}
          at={note.at}
          min={bounds.start}
          max={bounds.end ?? now.getTime()}
          save={change}
          onCancel={() => show('view')}
        />
      </li>
    );
  }

  return (
    <li className={className}>
      <time className="peck-note-time peck-count" dateTime={new Date(note.at).toISOString()}>
        {label}
      </time>
      <div className="peck-markdown peck-note-text" dangerouslySetInnerHTML={html} />
      {mode === 'view' && (
        <div className="peck-note-actions">
          <button type="button" className="peck-button peck-button--quiet" onClick={() => show('edit')}>
            Edit
          </button>
          <button type="button" className="peck-button peck-button--quiet" onClick={() => show('delete')}>
            Delete
          </button>
        </div>
      )}
      {mode === 'delete' && (
        <div className="peck-note-confirm" role="group" aria-label="Delete this note">
          <p>Delete this note?</p>
          <div className="peck-note-actions">
            <button type="button" className="peck-button" disabled={busy} onClick={() => void remove()}>
              Delete
            </button>
            <button type="button" className="peck-button peck-button--quiet" disabled={busy} onClick={() => show('view')}>
              Keep
            </button>
          </div>
        </div>
      )}
      {sentence !== null && (
        <p role="alert" className="peck-note-sentence">
          {sentence}
        </p>
      )}
    </li>
  );
}
