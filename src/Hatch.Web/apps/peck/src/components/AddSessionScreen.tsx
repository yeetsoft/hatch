import { useId, useRef, useState, type FormEvent, type RefObject } from 'react';
import type { MarkdownEditorHandle } from '@hatch/ui/markdownEditor';
import { keep } from '../keep';
import { newId } from '../keep/uuid';
import type { AddSessionOutcome } from '../keep/workSession';
import { toLocalInput } from '../lib/clockTime';
import { outcomeSentence } from '../lib/clockWords';
import { addOf, blankAdd, momentAtOrAfter, openingDay, typeEnd, typeHours, type AddTyped } from '../lib/sessionAdd';
import { today } from '../lib/reportPeriod';
import { timePath } from '../lib/route';
import { useNow } from '../lib/useNow';
import { goBack, replace, useSearch } from '../lib/useRoute';
import { AttachControl } from './AttachControl';
import { NoteBox, noteBoxField } from './NoteBox';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { HatchEntry } from './HatchEntry';
import { StatusStrip } from './StatusStrip';
import { TicketButton } from './TicketButton';

/** One note of the form: its text, and the clock time it was made at, or empty for the end of the session. `key` is its own, so a removed note takes nothing else with it. */
type FormNote = { key: string; text: string; at: string };

type Form = {
  typed: AddTyped;
  purpose: string;
  notes: FormNote[];
  /** The id the next save sends. A save sent again, after an answer that never came, writes once. */
  id: string;
  /** A save has been tried under `id`: a change after it makes the form a new session, so an edit is never swallowed by an old id. */
  attempted: boolean;
  busy: boolean;
  sentence: string | null;
};

/** The month of a day, as the Time page's address holds it. */
const monthOfDay = (day: string): string => day.slice(0, 7);

/**
 * `/peck/time/new`: adds a whole session after the fact - the day, the start and the end or the hours, what it was for,
 * and any number of notes. Hatch writes it in one save, so a refusal writes none of it and the form stays as typed.
 * Needs signal, and is never queued.
 */
export function AddSessionScreen() {
  const now = useNow();
  const search = useSearch();
  const ids = useId();
  const purposeLine = useRef<HTMLInputElement>(null);
  // Each note's box by its key, so its Ticket button writes into its own box.
  const noteBoxes = useRef(new Map<string, MarkdownEditorHandle>());
  // The keys of the notes whose file is still uploading: their links are not in the text yet, so Save waits.
  const [attaching, setAttaching] = useState<ReadonlySet<string>>(() => new Set());
  const [form, setForm] = useState<Form>(() => ({
    typed: blankAdd(openingDay(new URLSearchParams(search).get('day'), today(new Date()))),
    purpose: '',
    notes: [],
    id: newId(),
    attempted: false,
    busy: false,
    sentence: null,
  }));
  const { typed, purpose, notes, busy, sentence } = form;
  const view = addOf(typed);
  const month = monthOfDay(typed.day === '' ? today(now) : typed.day);

  /** Any change is the person's: it clears a refusal, and after a try it is a new session with an id of its own. */
  const change = (next: Partial<Pick<Form, 'typed' | 'purpose' | 'notes'>>) =>
    setForm((was) => ({ ...was, ...next, id: was.attempted ? newId() : was.id, attempted: false, sentence: null }));

  const uploading = (key: string) => (busy: boolean) =>
    setAttaching((was) => {
      const next = new Set(was);
      if (busy) next.add(key);
      else next.delete(key);
      return next;
    });

  /** A note's box as `AttachControl` reads it: looked up when it is used, since the box mounts after the render. */
  const boxOf = (key: string): RefObject<MarkdownEditorHandle | null> => ({
    get current() {
      return noteBoxes.current.get(key) ?? null;
    },
  });

  const changeNote = (key: string, next: Partial<FormNote>) => change({ notes: notes.map((note) => (note.key === key ? { ...note, ...next } : note)) });

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!view.sendable || view.startAt === null || view.endAt === null || busy || attaching.size > 0) return;
    const startAt = view.startAt;
    const endAt = view.endAt;
    setForm((was) => ({ ...was, busy: true, attempted: true, sentence: null }));

    const outcome = await keep
      .addSession({
        id: form.id,
        startedAt: startAt.toISOString(),
        endedAt: endAt.toISOString(),
        purpose,
        notes: notes
          .filter((note) => note.text.trim() !== '')
          .map((note) => ({ text: note.text, at: momentAtOrAfter(startAt, note.at)?.toISOString() })),
      })
      .catch((): AddSessionOutcome => ({ kind: 'failed' }));

    if (outcome.kind === 'ok') {
      replace(timePath(monthOfDay(toLocalInput(startAt))));
      return;
    }
    // Nothing typed is cleared.
    setForm((was) => ({ ...was, busy: false, sentence: outcomeSentence('add', outcome) ?? '' }));
  }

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
            <p className="peck-list-masthead-name">Time</p>
          </div>
          <h1>Add a session</h1>
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-time-page peck-session-page">
        <form className="peck-card peck-session-form" aria-label="Add a session" onSubmit={(event) => void save(event)}>
          <div className="peck-session-field">
            <label htmlFor={`${ids}-day`}>Day</label>
            <input
              id={`${ids}-day`}
              className="peck-session-input"
              type="date"
              required
              max={today(now)}
              value={typed.day}
              readOnly={busy}
              onChange={(event) => change({ typed: { ...typed, day: event.target.value } })}
            />
          </div>

          <div className="peck-add-times">
            <div className="peck-session-field">
              <label htmlFor={`${ids}-start`}>Start</label>
              <input
                id={`${ids}-start`}
                className="peck-session-input"
                type="time"
                required
                value={typed.start}
                readOnly={busy}
                onChange={(event) => change({ typed: { ...typed, start: event.target.value } })}
              />
            </div>
            <div className="peck-session-field">
              <label htmlFor={`${ids}-end`}>End</label>
              <input
                id={`${ids}-end`}
                className="peck-session-input"
                type="time"
                value={view.end}
                readOnly={busy}
                onChange={(event) => change({ typed: typeEnd(typed, event.target.value) })}
              />
            </div>
            <div className="peck-session-field">
              <label htmlFor={`${ids}-hours`}>Hours</label>
              <input
                id={`${ids}-hours`}
                className="peck-session-input"
                type="text"
                inputMode="decimal"
                autoComplete="off"
                placeholder="1.5"
                value={view.hours}
                readOnly={busy}
                onChange={(event) => change({ typed: typeHours(typed, event.target.value) })}
              />
            </div>
          </div>

          <div className="peck-session-field">
            <label htmlFor={`${ids}-purpose`}>What was it for?</label>
            <input
              id={`${ids}-purpose`}
              ref={purposeLine}
              className="peck-session-input"
              type="text"
              maxLength={300}
              value={purpose}
              readOnly={busy}
              onChange={(event) => change({ purpose: event.target.value })}
            />
            <div className="peck-ticket-row">
              <TicketButton box={() => purposeLine.current} disabled={busy} label="Ticket for the purpose" onInsert={(next) => change({ purpose: next })} />
            </div>
          </div>

          <section className="peck-add-notes" aria-label="Notes">
            <h2 className="peck-session-heading">Notes</h2>
            {notes.length > 0 && (
              <ol className="peck-add-note-list">
                {notes.map((note, index) => (
                  <li key={note.key} className="peck-add-note">
                    <label htmlFor={`${ids}-note-${note.key}`}>Note {index + 1}</label>
                    <AttachControl
                      box={boxOf(note.key)}
                      disabled={busy}
                      onUploading={uploading(note.key)}
                      actions={
                        <TicketButton
                          box={() => noteBoxField(noteBoxes.current.get(note.key) ?? null, note.text)}
                          disabled={busy}
                          label={`Ticket for note ${index + 1}`}
                          onInsert={(next) => changeNote(note.key, { text: next })}
                        />
                      }
                    >
                      <NoteBox
                        id={`${ids}-note-${note.key}`}
                        handle={(element) => {
                          if (element === null) noteBoxes.current.delete(note.key);
                          else noteBoxes.current.set(note.key, element);
                        }}
                        value={note.text}
                        onChange={(text) => changeNote(note.key, { text })}
                        rows={3}
                        ariaLabel={`Note ${index + 1}`}
                        readOnly={busy}
                      />
                    </AttachControl>
                    <label htmlFor={`${ids}-at-${note.key}`}>Time of note {index + 1}</label>
                    <input
                      id={`${ids}-at-${note.key}`}
                      className="peck-session-input"
                      type="time"
                      value={note.at}
                      readOnly={busy}
                      onChange={(event) => changeNote(note.key, { at: event.target.value })}
                    />
                    <p className="peck-muted peck-add-note-hint">Left blank, it is the end of the session.</p>
                    <button
                      type="button"
                      className="peck-button peck-button--quiet"
                      disabled={busy}
                      aria-label={`Remove note ${index + 1}`}
                      onClick={() => change({ notes: notes.filter((one) => one.key !== note.key) })}
                    >
                      Remove
                    </button>
                  </li>
                ))}
              </ol>
            )}
            <button
              type="button"
              className="peck-button peck-button--quiet"
              disabled={busy}
              onClick={() => change({ notes: [...notes, { key: newId(), text: '', at: '' }] })}
            >
              Add a note
            </button>
          </section>

          {sentence !== null && (
            <p role="alert" className="peck-session-sentence">
              {sentence}
            </p>
          )}

          <div className="peck-note-actions">
            <button type="submit" className="peck-button" disabled={!view.sendable || busy || attaching.size > 0}>
              Save
            </button>
            <button type="button" className="peck-button peck-button--quiet" disabled={busy} onClick={() => goBack(timePath(month))}>
              Cancel
            </button>
          </div>
        </form>
      </main>
    </>
  );
}
