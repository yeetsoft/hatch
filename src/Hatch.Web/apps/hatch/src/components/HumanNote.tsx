import { useState } from 'react';
import { Card, Field } from '@hatch/ui';
import type { HumanNote as HumanNoteValue } from '../types';
import {
  HUMAN_NOTE_MAX_DO,
  HUMAN_NOTE_MAX_MINUTES,
  HUMAN_NOTE_MAX_WITH,
  HUMAN_NOTE_MIN_MINUTES,
  hasSentence,
  minutesDraft,
  minutesOf,
  oneLine,
  withPart,
} from '../lib/humanNote';

/**
 * What a person will do on this ticket, how long it takes, and what it is done with - the three parts of
 * its human note. Presentational: the page owns the call, and `error` is the API's own sentence.
 *
 * Each part is its own field and saves on blur, keeping the other two as the ticket holds them, and each
 * re-syncs from the ticket on its own - so a save that came back does not wipe what is being typed in
 * another. The note is information and not permission: it changes nothing about who works the ticket.
 */
export function HumanNote({
  note,
  error,
  onSave,
}: {
  note: HumanNoteValue | null | undefined;
  error: string | null;
  onSave: (note: HumanNoteValue) => void;
}) {
  return (
    <Card className="hatch-human-note">
      <h2 className="hatch-section-title">Human work note</h2>
      <p className="hatch-section-hint text-muted">
        {hasSentence(note)
          ? 'What a person reads on the waiting list before they start.'
          : 'Nobody has written what to do, so the waiting list shows only the title.'}
      </p>
      <div className="hatch-issue-controls">
        <TextPart
          label="What to do"
          hint={`One or two sentences, up to ${HUMAN_NOTE_MAX_DO} characters.`}
          maxLength={HUMAN_NOTE_MAX_DO}
          saved={note?.do ?? null}
          onCommit={(text) => onSave(withPart(note, { do: text === '' ? null : text }))}
        />
        <MinutesPart
          saved={note?.minutes ?? null}
          onCommit={(minutes) => onSave(withPart(note, { minutes }))}
        />
        <TextPart
          label="Done with"
          hint={`Tickets of one project with the same words are done in one sitting, up to ${HUMAN_NOTE_MAX_WITH} characters.`}
          maxLength={HUMAN_NOTE_MAX_WITH}
          saved={note?.with ?? null}
          onCommit={(text) => onSave(withPart(note, { with: text === '' ? null : text }))}
        />
      </div>
      {error !== null && <p className="text-danger">{error}</p>}
    </Card>
  );
}

function TextPart({
  label,
  hint,
  maxLength,
  saved,
  onCommit,
}: {
  label: string;
  hint: string;
  maxLength: number;
  saved: string | null;
  onCommit: (text: string) => void;
}) {
  const [draft, setDraft] = useState(saved ?? '');
  const [known, setKnown] = useState(saved);

  // Re-syncs when the ticket changes underneath - see WipLimitField.
  if (saved !== known) {
    setKnown(saved);
    setDraft(saved ?? '');
  }

  return (
    <Field label={label} hint={hint}>
      <input
        type="text"
        value={draft}
        maxLength={maxLength}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          const next = oneLine(draft);
          if (next !== (saved ?? '')) onCommit(next);
        }}
      />
    </Field>
  );
}

function MinutesPart({ saved, onCommit }: { saved: number | null; onCommit: (minutes: number | null) => void }) {
  const [draft, setDraft] = useState(minutesDraft(saved));
  const [known, setKnown] = useState(saved);

  if (saved !== known) {
    setKnown(saved);
    setDraft(minutesDraft(saved));
  }

  return (
    <Field label="Minutes" hint={`A whole number from ${HUMAN_NOTE_MIN_MINUTES} to ${HUMAN_NOTE_MAX_MINUTES}.`}>
      <input
        type="number"
        inputMode="numeric"
        min={HUMAN_NOTE_MIN_MINUTES}
        max={HUMAN_NOTE_MAX_MINUTES}
        step={1}
        value={draft}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={() => {
          const next = minutesOf(draft);
          if (next !== null && Number.isNaN(next)) setDraft(minutesDraft(saved));
          else if (next !== saved) onCommit(next);
        }}
      />
    </Field>
  );
}
