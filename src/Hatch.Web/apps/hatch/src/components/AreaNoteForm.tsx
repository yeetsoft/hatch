import { useState } from 'react';
import { Button, Field } from '@hatch/ui';
import { FormGroup, Refusal } from './ReadinessCapabilityForms';
import { AREA_NOTE_MAX, noteDraft, writeClearNote, writeSetNote } from '../lib/readinessShaping';
import { useWrite } from '../lib/useWrite';
import type { ReadinessArea } from '../types';

/**
 * The field an area's note is written in, in place of the foot's row of presses: holding the note where there is one,
 * with Save, Clear and Cancel. A refusal shows under the field and what was typed stays. Save restamps the note's
 * writer and day even where the text is unchanged - that is how a person confirms an old note.
 */
export function AreaNoteForm({
  area,
  onChanged,
  onClose,
}: {
  area: ReadinessArea;
  /** Reads the page again once a write has gone through. */
  onChanged: () => Promise<void> | void;
  onClose: () => void;
}) {
  const [text, setText] = useState(area.note ?? '');
  const { busy, error, run } = useWrite(async () => {
    await onChanged();
    onClose();
  });

  const draft = noteDraft(text);

  return (
    <FormGroup label={`Note: ${area.name}`} onCancel={onClose}>
      <Field label={`Note (up to ${AREA_NOTE_MAX} characters)`}>
        <textarea
          value={text}
          rows={2}
          disabled={busy}
          autoFocus
          onChange={(e) => setText(e.target.value)}
          aria-label={`Note: ${area.name}`}
        />
      </Field>
      {draft.sentence && (
        <p className="text-danger" role="alert">
          {draft.sentence}
        </p>
      )}
      <div className="hatch-readiness-cap-form__presses">
        <Button
          variant="primary"
          loading={busy}
          disabled={!draft.ok}
          aria-label={`Save the note: ${area.name}`}
          onClick={() => void run(() => writeSetNote(area.id, text.trim()))}
        >
          Save
        </Button>
        <Button
          disabled={busy || area.note === null}
          aria-label={`Clear the note: ${area.name}`}
          onClick={() => void run(() => writeClearNote(area.id))}
        >
          Clear
        </Button>
        <Button disabled={busy} aria-label={`Cancel the note: ${area.name}`} onClick={onClose}>
          Cancel
        </Button>
      </div>
      <Refusal error={error} />
    </FormGroup>
  );
}
