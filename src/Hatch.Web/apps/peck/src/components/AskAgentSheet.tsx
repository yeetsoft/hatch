import { useState } from 'react';
import { AgentMark } from './AgentMark';
import { Sheet } from './Sheet';

/**
 * What the sheet holds: the agent's mark, an optional box for what to draft,
 * and the Draft it button, always on. Pure, given what `AskAgentSheet` holds,
 * so it can be read without opening the dialog. `noSignal` draws the same
 * sentence the box and the bar read, since asking still works and waits.
 */
export function AskAgentChoices({ note, noSignal, onNote, onSubmit }: { note: string; noSignal?: boolean; onNote: (text: string) => void; onSubmit: () => void }) {
  return (
    <form
      className="peck-ask-agent"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit();
      }}
    >
      <p className="peck-ask-agent-who">
        <AgentMark />
        <span>Your agent</span>
      </p>
      <label className="peck-ask-agent-note">
        <span className="peck-label">What do you want?</span>
        <textarea className="peck-ask-agent-note-input" name="note" value={note} rows={3} placeholder="Optional" onChange={(event) => onNote(event.target.value)} />
      </label>
      {noSignal && <p className="peck-ask-agent-no-signal">No signal. Your agent is told when this phone has signal.</p>}
      <button type="submit" className="peck-sheet-choice peck-ask-agent-button">
        Draft it
      </button>
    </form>
  );
}

/**
 * The sheet Draft it opens: a dialog titled Ask your agent that traps focus and gives
 * it back to what opened it (the caller does, through `useHandOff`). Pressing
 * Draft it gives `onAsk` the note, trimmed and left out where blank, then shuts
 * the sheet.
 */
export function AskAgentSheet({ noSignal, onAsk, onClose }: { noSignal?: boolean; onAsk: (note?: string) => void; onClose: () => void }) {
  const [note, setNote] = useState('');

  return (
    <Sheet title="Ask your agent" onClose={onClose}>
      <AskAgentChoices
        note={note}
        noSignal={noSignal}
        onNote={setNote}
        onSubmit={() => {
          const trimmed = note.trim();
          onAsk(trimmed === '' ? undefined : trimmed);
          onClose();
        }}
      />
    </Sheet>
  );
}
