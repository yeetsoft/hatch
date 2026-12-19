import type { ReactNode, Ref } from 'react';
import { Button } from '@hatch/ui';
import { sendsMessage } from '../lib/composerKey';

/** The box a message is typed into, at the foot of the thread and of the phone's list. */
export function AssistantComposer({
  value,
  placeholder,
  hint,
  running = false,
  stopping = false,
  sending = false,
  disabled = false,
  locked = false,
  noStop = false,
  error = null,
  notes = [],
  onChange,
  onSend,
  onStop,
  inputRef,
  above,
}: {
  value: string;
  placeholder: string;
  hint: ReactNode;
  /** A turn is open: Stop stands in for Send. */
  running?: boolean;
  /** A stop has been asked for and the turn has not yet ended. */
  stopping?: boolean;
  sending?: boolean;
  /** There is nothing to send to. */
  disabled?: boolean;
  /** The runner cannot answer: the box is greyed, and what is typed is not sent. */
  locked?: boolean;
  /** Nothing is running that Stop could reach, though a turn reads as open. */
  noStop?: boolean;
  /** The board's words for what it refused. */
  error?: string | null;
  /** Muted lines under the box. */
  notes?: string[];
  onChange: (value: string) => void;
  onSend: () => void;
  onStop?: () => void;
  /** The box itself, for a caller that puts the cursor in it. */
  inputRef?: Ref<HTMLTextAreaElement>;
  /** Drawn first in the foot, above the box. */
  above?: ReactNode;
}) {
  const showStop = running && !noStop;
  const canSend = !showStop && !sending && !disabled && !locked && value.trim() !== '';

  return (
    <div className="hatch-assistant-foot">
      {above}
      {error && (
        <p className="text-danger hatch-assistant-foot__error" role="alert">
          {error}
        </p>
      )}
      <div className={`hatch-assistant-box${locked ? ' hatch-assistant-box--locked' : ''}`}>
        <textarea
          ref={inputRef}
          className="hatch-assistant-box__input"
          rows={2}
          aria-label="Message"
          placeholder={placeholder}
          disabled={locked}
          value={value}
          onChange={(e) => onChange(e.target.value)}
          onKeyDown={(e) => {
            const press = { key: e.key, shiftKey: e.shiftKey, isComposing: e.nativeEvent.isComposing, keyCode: e.keyCode };
            if (!sendsMessage(press)) return;
            e.preventDefault();
            if (canSend) onSend();
          }}
        />
        {showStop ? (
          <Button onClick={onStop} disabled={stopping}>
            {stopping ? 'Stopping…' : 'Stop'}
          </Button>
        ) : (
          <Button variant="primary" disabled={!canSend} onClick={onSend}>
            Send
          </Button>
        )}
      </div>
      <div className="hatch-assistant-hint">
        <span>{hint}</span>
        <span>Enter sends</span>
      </div>
      {notes.map((note) => (
        <p key={note} className="hatch-assistant-note">
          {note}
        </p>
      ))}
    </div>
  );
}
