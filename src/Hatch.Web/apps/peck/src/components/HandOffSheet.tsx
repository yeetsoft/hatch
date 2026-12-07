import { useState } from 'react';
import type { ListMember } from '../keep/types';
import type { MyAgent } from '../lib/myAgent';
import { AgentMark } from './AgentMark';
import { Avatar } from './Avatar';
import { Sheet } from './Sheet';

/** Who a hand-off goes to, as Hatch's hand-off names them: a person, or the person's own agent's key. */
export type HandOffTo = { kind: 'person' | 'key'; id: string };

/**
 * The value of the agent's radio. A person's id is a GUID, so it can never be this.
 */
export const AGENT = 'agent';

/**
 * What pressing Hand off sends: who was picked and the note, trimmed and left out
 * where blank. Null while nobody is picked, so nothing is sent. `agent` is the
 * person's agent where the list has one: picking `AGENT` sends its key.
 */
export function handOffOf(picked: string | null, note: string, agent: MyAgent | null = null): { to: HandOffTo; note?: string } | null {
  if (picked === null) return null;
  // The agent picked but gone from the list since: nothing to send.
  if (picked === AGENT && !agent) return null;
  const to: HandOffTo = picked === AGENT && agent ? { kind: 'key', id: agent.id } : { kind: 'person', id: picked };
  const trimmed = note.trim();
  return trimmed === '' ? { to } : { to, note: trimmed };
}

/**
 * What the sheet holds: "Your agent" first where the person has one, then the
 * list's other people, each a radio with an avatar and a name; a box for a note,
 * and the Hand off button, off until somebody is picked. Pure, given what
 * `HandOffSheet` holds, so it can be read without opening the dialog. `members`
 * are the people the todo can go to: never the person. It may be none, where
 * `agent` is there.
 */
export function HandOffChoices({
  members,
  agent,
  picked,
  note,
  onPick,
  onNote,
  onSubmit,
}: {
  members: readonly ListMember[];
  agent?: MyAgent | null;
  picked: string | null;
  note: string;
  onPick: (picked: string) => void;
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
        {agent && (
          <label className="peck-handoff-person peck-handoff-agent">
            <input type="radio" name="peck-handoff-to" value={AGENT} checked={picked === AGENT} onChange={() => onPick(AGENT)} />
            <AgentMark />
            <span className="peck-avatar-name">Your agent</span>
          </label>
        )}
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
 * Hand off gives `onHandOff` who it goes to and the note, then shuts the sheet.
 */
export function HandOffSheet({
  members,
  agent = null,
  onHandOff,
  onClose,
}: {
  members: readonly ListMember[];
  agent?: MyAgent | null;
  onHandOff: (to: HandOffTo, note?: string) => void;
  onClose: () => void;
}) {
  const [picked, setPicked] = useState<string | null>(null);
  const [note, setNote] = useState('');

  return (
    <Sheet title="Hand off" onClose={onClose}>
      <HandOffChoices
        members={members}
        agent={agent}
        picked={picked}
        note={note}
        onPick={setPicked}
        onNote={setNote}
        onSubmit={() => {
          const sent = handOffOf(picked, note, agent);
          if (!sent) return;
          onHandOff(sent.to, sent.note);
          onClose();
        }}
      />
    </Sheet>
  );
}
