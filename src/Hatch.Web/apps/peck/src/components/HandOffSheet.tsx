import { useState } from 'react';
import type { ListMember } from '../keep/types';
import { Avatar } from './Avatar';
import { Sheet } from './Sheet';

/**
 * What pressing Hand off sends: the person picked and the note, trimmed and left
 * out where blank. Null while nobody is picked, so nothing is sent.
 */
export function handOffOf(picked: string | null, note: string): { personId: string; note?: string } | null {
  if (picked === null) return null;
  const trimmed = note.trim();
  return trimmed === '' ? { personId: picked } : { personId: picked, note: trimmed };
}

/**
 * What the sheet holds: the list's other people as radios, each an avatar and a
 * name, a box for a note, and the Hand off button, off until somebody is picked.
 * Pure, given what `HandOffSheet` holds, so it can be read without opening the
 * dialog. `members` are the people the todo can go to: never the person, never nobody.
 */
export function HandOffChoices({
  members,
  picked,
  note,
  onPick,
  onNote,
  onSubmit,
}: {
  members: readonly ListMember[];
  picked: string | null;
  note: string;
  onPick: (personId: string) => void;
  onNote: (text: string) => void;
  onSubmit: () => void;
}) {
  return (
    <form
      className="peck-handoff"
      onSubmit={(event) => {
        event.preventDefault();
        if (picked !== null) onSubmit();
      }}
    >
      <fieldset className="peck-handoff-people">
        <legend className="peck-label">Hand off to</legend>
        {members.map((member) => (
          <label key={member.personId} className="peck-handoff-person">
            <input type="radio" name="peck-handoff-to" value={member.personId} checked={picked === member.personId} onChange={() => onPick(member.personId)} />
            <Avatar name={member.name} showName small />
          </label>
        ))}
      </fieldset>
      <label className="peck-handoff-note">
        <span className="peck-label">Note</span>
        <textarea className="peck-handoff-note-input" name="note" value={note} rows={3} placeholder="Optional" onChange={(event) => onNote(event.target.value)} />
      </label>
      <button type="submit" className="peck-sheet-choice peck-handoff-button" disabled={picked === null}>
        Hand off
      </button>
    </form>
  );
}

/**
 * The sheet Hand off opens: a dialog titled Hand off that traps focus and gives
 * it back to what opened it (the caller does, through `useHandOff`). Pressing
 * Hand off gives `onHandOff` the person and the note, then shuts the sheet.
 */
export function HandOffSheet({ members, onHandOff, onClose }: { members: readonly ListMember[]; onHandOff: (personId: string, note?: string) => void; onClose: () => void }) {
  const [picked, setPicked] = useState<string | null>(null);
  const [note, setNote] = useState('');

  return (
    <Sheet title="Hand off" onClose={onClose}>
      <HandOffChoices
        members={members}
        picked={picked}
        note={note}
        onPick={setPicked}
        onNote={setNote}
        onSubmit={() => {
          const sent = handOffOf(picked, note);
          if (!sent) return;
          onHandOff(sent.personId, sent.note);
          onClose();
        }}
      />
    </Sheet>
  );
}
