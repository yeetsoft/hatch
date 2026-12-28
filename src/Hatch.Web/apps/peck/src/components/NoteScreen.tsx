import { useEffect, useRef, useState } from 'react';
import type { MarkdownEditorHandle } from '@hatch/ui/markdownEditor';
import { keep } from '../keep';
import type { TimeTicket, TodoLine } from '../keep/timeMonth';
import type { AddNoteOutcome, Note, NotesOutcome } from '../keep/workSession';
import { outcomeSentence } from '../lib/clockWords';
import { entriesByTime, mergeNotes, noteTimeLabel } from '../lib/noteList';
import { goBack } from '../lib/useRoute';
import { useWorkSession } from '../lib/useWorkSession';
import { AttachControl } from './AttachControl';
import { ClockInButton } from './ClockInButton';
import { NoteBox, noteBoxField } from './NoteBox';
import { NoteRow } from './NoteRow';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { HatchEntry } from './HatchEntry';
import { StatusStrip } from './StatusStrip';
import { SessionTickets } from './TicketChips';
import { TicketButton } from './TicketButton';
import { TodoLineRow } from './TodoLineRow';

/** Where the notes stand: being read, read, or why they could not be. The notes held are shown whatever this says. */
type Reading = 'loading' | 'ok' | 'needs-signal' | 'failed' | 'signed-out' | 'none';

type View = { reading: Reading; notes: Note[]; lines: TodoLine[]; tickets: TimeTicket[] };

/** What stands where the notes would, for a read that did not bring them. */
function readingWords(reading: Reading): string | null {
  switch (reading) {
    case 'needs-signal':
      return 'Notes need signal to show.';
    case 'failed':
      return 'Hatch could not read the notes.';
    case 'signed-out':
      return 'Hatch has signed you out. Sign in, then try again.';
    case 'none':
      return 'Hatch says you are not clocked in.';
    default:
      return null;
  }
}

/**
 * `/peck/note`: what the person just did, for the work session running. A box and **Save**, and under it the
 * session's notes, oldest first. Notes are read from Hatch and saved to it when the person asks, never queued, so
 * both need signal; only what is typed and not yet saved is kept on the phone, and comes back when the form opens.
 */
export function NoteScreen() {
  const { ready, session, now } = useWorkSession();
  const [text, setText] = useState('');
  // Whether the phone has said what was typed before: the box waits for it, so a draft is never typed over.
  const [drafted, setDrafted] = useState(false);
  const [view, setView] = useState<View>({ reading: 'loading', notes: [], lines: [], tickets: [] });
  const [sending, setSending] = useState(false);
  const [sentence, setSentence] = useState<string | null>(null);
  // A file is being uploaded: its link is not in the text yet, so Save waits.
  const [attaching, setAttaching] = useState(false);
  const box = useRef<MarkdownEditorHandle>(null);
  const sessionId = session?.id ?? null;

  function read(live: () => boolean) {
    void keep.workNotes().then(
      (outcome: NotesOutcome) => {
        if (!live()) return;
        setView((was) => ({
          reading: outcome.kind === 'ok' ? 'ok' : outcome.kind === 'refused' ? 'failed' : outcome.kind,
          notes: outcome.kind === 'ok' ? mergeNotes(was.notes, outcome.notes) : was.notes,
          tickets: outcome.kind === 'ok' ? (outcome.tickets ?? was.tickets) : was.tickets,
          // Replaced, not merged: a todo deleted since the last read has no line any more.
          lines: outcome.kind === 'ok' ? outcome.lines : was.lines,
        }));
      },
      () => {
        if (live()) setView((was) => ({ ...was, reading: 'failed' }));
      },
    );
  }

  // Opening the form, or the session changing under it: what was typed comes back, and the notes are read.
  useEffect(() => {
    if (sessionId === null) return;
    let open = true;
    const live = () => open;
    setView({ reading: 'loading', notes: [], lines: [], tickets: [] });
    void keep.noteDraft().then(
      (draft) => {
        if (!open) return;
        // Typing that began before the answer came is the person's.
        setText((typed) => (typed === '' ? draft : typed));
        setDrafted(true);
        box.current?.focus();
      },
      () => {
        if (open) setDrafted(true);
      },
    );
    read(live);
    // Signal coming back is the cue to read the notes again.
    const onOnline = () => read(live);
    window.addEventListener('online', onOnline);
    return () => {
      open = false;
      window.removeEventListener('online', onOnline);
    };
    // `read` closes over setters only.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sessionId]);

  function retry() {
    setView((was) => ({ ...was, reading: 'loading' }));
    read(() => true);
  }

  function change(next: string) {
    setText(next);
    setSentence(null);
    void keep.setNoteDraft(next).catch(() => {});
  }

  async function save() {
    if (sending || attaching || text.trim() === '') return;
    setSending(true);
    setSentence(null);
    const outcome = await keep.addNote(text).catch((): AddNoteOutcome => ({ kind: 'failed' }));
    if (outcome.kind === 'ok') {
      setText('');
      const saved = outcome.note;
      setView((was) => ({ ...was, notes: mergeNotes(was.notes, [saved]) }));
      // The note may name a ticket the chips do not show yet.
      read(() => true);
    } else {
      // Hatch's own sentence where it gave one; the text stays in the box.
      setSentence(outcomeSentence('note', outcome));
    }
    setSending(false);
    box.current?.focus();
  }

  const words = readingWords(view.reading);
  const blank = text.trim() === '';

  return (
    <>
      <header className="peck-masthead peck-note-masthead">
        <div className="peck-note-masthead-top">
          <button type="button" className="peck-todo-back" onClick={() => goBack('/peck/')}>
            ‹ Back
          </button>
          <PeckMark className="peck-mark" size={20} />
          <HatchEntry size={20} />
        </div>
        <h1>Notes</h1>
      </header>
      <StatusStrip />
      <main className="peck-page peck-note-page">
        {ready && sessionId === null && (
          <section className="peck-card peck-note-none">
            <p>You are not clocked in, so there is nothing to note yet.</p>
            <ClockInButton />
          </section>
        )}
        {sessionId !== null && (
          <>
            <form
              className="peck-note-form"
              onSubmit={(event) => {
                event.preventDefault();
                void save();
              }}
            >
              <label htmlFor="peck-note-box">What did you just do?</label>
              <AttachControl
                box={box}
                disabled={sending || !drafted}
                onUploading={setAttaching}
                actions={<TicketButton box={() => noteBoxField(box.current, text)} disabled={sending || !drafted} onInsert={(next) => change(next)} />}
              >
                <NoteBox
                  id="peck-note-box"
                  handle={box}
                  value={text}
                  onChange={change}
                  rows={4}
                  ariaLabel="What did you just do?"
                  readOnly={sending || !drafted}
                  onCtrlEnter={() => void save()}
                />
              </AttachControl>
              <div className="peck-note-actions">
                <button type="submit" className="peck-button" disabled={sending || blank || attaching}>
                  Save
                </button>
                <span className="peck-muted peck-note-hint">Ctrl+Enter or Command+Enter saves.</span>
              </div>
              {sentence !== null && (
                <p role="alert" className="peck-note-sentence">
                  {sentence}
                </p>
              )}
            </form>

            <SessionTickets tickets={view.tickets} />

            <section className="peck-note-notes" aria-label="Notes so far">
              {view.reading === 'loading' && view.notes.length === 0 && view.lines.length === 0 && (
                <p className="peck-muted" role="status">
                  Reading the notes…
                </p>
              )}
              {words !== null && (
                <p role="alert" className="peck-note-reading">
                  {words}
                </p>
              )}
              {view.reading === 'failed' && (
                <button type="button" className="peck-button peck-button--quiet" onClick={retry}>
                  Try again
                </button>
              )}
              {view.reading === 'ok' && view.notes.length === 0 && view.lines.length === 0 && <p className="peck-muted">No notes yet.</p>}
              {view.notes.length + view.lines.length > 0 && (
                <ol className="peck-note-list">
                  {entriesByTime(view.notes, view.lines).map((entry) =>
                    entry.type === 'note' ? (
                      <NoteRow
                        key={entry.note.id}
                        session={sessionId}
                        note={entry.note}
                        label={noteTimeLabel(entry.note.at, now)}
                        bounds={{ start: Date.parse(session?.startedAt ?? ''), end: null }}
                        now={now}
                        tickets={view.tickets}
                        onChanged={(changed) => {
                          setView((was) => ({ ...was, notes: mergeNotes(was.notes, [changed]) }));
                          read(() => true);
                        }}
                        onRemoved={(id) => {
                          setView((was) => ({ ...was, notes: was.notes.filter((one) => one.id !== id) }));
                          read(() => true);
                        }}
                      />
                    ) : (
                      <TodoLineRow key={entry.line.id} line={entry.line} label={noteTimeLabel(entry.line.at, now)} />
                    ),
                  )}
                </ol>
              )}
            </section>
          </>
        )}
      </main>
    </>
  );
}
