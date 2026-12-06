import { useId, useRef, useState } from 'react';
import { keep } from '../keep';
import { CAPTURE_SOURCE, captureOutcome } from '../lib/captureLine';
import { useKeyboardInset } from '../lib/useKeyboardInset';

export interface CaptureViewProps {
  text: string;
  error: string | null;
  onType: (text: string) => void;
  onSubmit: () => void;
  inputRef?: React.Ref<HTMLInputElement>;
}

/** The bar as drawn: one line, a `+`, and under them the sentence a refused line is told. Pure, given what `CaptureBar` holds. */
export function CaptureView({ text, error, onType, onSubmit, inputRef }: CaptureViewProps) {
  const errorId = useId();
  return (
    <form
      className="peck-capture-bar"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit();
      }}
    >
      <div className="peck-capture-row">
        <input
          ref={inputRef}
          type="text"
          className="peck-capture-input"
          value={text}
          onChange={(event) => onType(event.target.value)}
          placeholder="Add a todo"
          aria-label="Add a todo"
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          enterKeyHint="send"
          autoComplete="off"
        />
        <button type="submit" className="peck-capture-button" aria-label="Add">
          <span aria-hidden="true">+</span>
        </button>
      </div>
      {error && (
        <p id={errorId} role="alert" className="peck-capture-error">
          {error}
        </p>
      )}
    </form>
  );
}

/**
 * The capture bar, fixed to the foot of a list above the keyboard: a line and
 * Enter (or the `+`) make one todo in the list's inbox, through the queue, so
 * it shows at once from the phone's own copy with no signal. The field is
 * cleared and keeps its focus for the next line. A blank line makes nothing;
 * one over the limit is refused with a sentence and left as typed.
 */
export function CaptureBar({ listKey }: { listKey: string }) {
  const [text, setText] = useState('');
  const [error, setError] = useState<string | null>(null);
  const input = useRef<HTMLInputElement>(null);
  useKeyboardInset();

  const submit = () => {
    const outcome = captureOutcome(text);
    if (outcome.kind === 'nothing') return;
    if (outcome.kind === 'refused') {
      setError(outcome.sentence);
      return;
    }
    // Cleared and focused at once, not after the write: the next line may be typed while this one is kept.
    setText('');
    setError(null);
    input.current?.focus();
    void keep.change({ kind: 'make', list: listKey, fields: { title: outcome.title, source: CAPTURE_SOURCE } }).catch(() => {
      // Nothing of it was kept: the line goes back, for the person to send again.
      setText((now) => (now === '' ? outcome.title : now));
    });
  };

  return (
    <CaptureView
      text={text}
      error={error}
      onType={(next) => {
        setText(next);
        setError(null);
      }}
      onSubmit={submit}
      inputRef={input}
    />
  );
}
