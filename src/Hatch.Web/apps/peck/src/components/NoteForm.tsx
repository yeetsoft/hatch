import { useId, useRef, useState, type FormEvent } from 'react';
import type { MarkdownEditorHandle } from '@hatch/ui/markdownEditor';
import { fromLocalInput, toLocalInput } from '../lib/clockTime';
import { AttachControl } from './AttachControl';
import { NoteBox, noteBoxField } from './NoteBox';
import { TicketButton } from './TicketButton';

/** What the form hands to `save`: the text as typed, and the moment the time box names. */
export type NoteDraftValues = { text: string; at: Date };

/** The latest minute at or before `at`, and the earliest at or after it: a `datetime-local` holds no seconds, so a bound inside a minute is read in. */
const floorMinute = (at: number): number => Math.floor(at / 60_000) * 60_000;
const ceilMinute = (at: number): number => Math.ceil(at / 60_000) * 60_000;

/**
 * A note's text and the time it was made at: a text box and a `datetime-local`, with **Save** and **Cancel**. The time
 * stays between `min` and `max` (milliseconds since 1970). `save` makes the call and answers the sentence of a call
 * that did not work, or null where it did - and then the form is the parent's to close. What is typed stays through a
 * refusal.
 */
export function NoteForm({
  heading,
  text,
  at,
  min,
  max,
  save,
  onCancel,
}: {
  heading: string;
  text: string;
  at: number;
  min?: number;
  max?: number;
  save: (values: NoteDraftValues) => Promise<string | null>;
  onCancel: () => void;
}) {
  const id = useId();
  const box = useRef<MarkdownEditorHandle>(null);
  const [view, setView] = useState({ typed: text, when: toLocalInput(new Date(at)), busy: false, sentence: null as string | null });
  // A file is being uploaded: its link is not in the text yet, so Save waits.
  const [attaching, setAttaching] = useState(false);
  const { typed, when, busy, sentence } = view;
  const moment = fromLocalInput(when);
  const ready = typed.trim() !== '' && moment !== null && !busy && !attaching;

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!ready || moment === null) return;
    setView((was) => ({ ...was, busy: true, sentence: null }));
    const refused = await save({ text: typed, at: moment }).catch((): string => 'Hatch could not do that. Try again.');
    setView((was) => ({ ...was, busy: false, sentence: refused }));
  }

  return (
    <form className="peck-note-edit" aria-label={heading} onSubmit={(event) => void submit(event)}>
      <label htmlFor={`${id}-text`}>Note</label>
      <AttachControl
        box={box}
        disabled={busy}
        onUploading={setAttaching}
        actions={<TicketButton box={() => noteBoxField(box.current, typed)} disabled={busy} onInsert={(next) => setView((was) => ({ ...was, typed: next }))} />}
      >
        <NoteBox id={`${id}-text`} handle={box} value={typed} onChange={(next) => setView({ ...view, typed: next })} rows={3} ariaLabel="Note" readOnly={busy} />
      </AttachControl>
      <label htmlFor={`${id}-at`}>Time</label>
      <input
        id={`${id}-at`}
        className="peck-session-input"
        type="datetime-local"
        value={when}
        min={min === undefined ? undefined : toLocalInput(new Date(ceilMinute(min)))}
        max={max === undefined ? undefined : toLocalInput(new Date(floorMinute(max)))}
        readOnly={busy}
        onChange={(event) => setView({ ...view, when: event.target.value })}
      />
      <div className="peck-note-actions">
        <button type="submit" className="peck-button" disabled={!ready}>
          Save
        </button>
        <button type="button" className="peck-button peck-button--quiet" disabled={busy} onClick={onCancel}>
          Cancel
        </button>
      </div>
      {sentence !== null && (
        <p role="alert" className="peck-note-sentence">
          {sentence}
        </p>
      )}
    </form>
  );
}
