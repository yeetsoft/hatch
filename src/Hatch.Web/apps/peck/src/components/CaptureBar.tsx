import { useId, useLayoutEffect, useRef, useState } from 'react';
import { keep } from '../keep';
import { CAPTURE_SOURCE, captureOutcome } from '../lib/captureLine';
import { heardNames, namesStartingWith } from '../lib/heardNames';
import { markWord, replaceWord } from '../lib/markWord';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useShownList } from '../lib/useShownList';
import { Avatar } from './Avatar';

export interface CaptureViewProps {
  text: string;
  error: string | null;
  /** The line as typed, and where the caret is in it. */
  onType: (text: string, caret: number) => void;
  onSubmit: () => void;
  inputRef?: React.Ref<HTMLInputElement>;
  /** The caret moved without the text changing. */
  onCaret?: (caret: number) => void;
  /** Names to offer for the word under the caret, in order. None draws nothing. */
  suggestions?: readonly string[];
  onPick?: (name: string) => void;
}

/** The bar as drawn: one line, a `+`, and under them the sentence a refused line is told. Pure, given what `CaptureBar` holds. */
export function CaptureView({ text, error, onType, onSubmit, inputRef, onCaret, suggestions = [], onPick }: CaptureViewProps) {
  const errorId = useId();
  return (
    <form
      className="peck-capture-bar"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit();
      }}
    >
      {suggestions.length > 0 && (
        <div className="peck-capture-names">
          {suggestions.map((name) => (
            <button
              key={name}
              type="button"
              className="peck-capture-name"
              // The input keeps its focus, so the keyboard stays up while a name is taken.
              onPointerDown={(event) => event.preventDefault()}
              onClick={() => onPick?.(name)}
            >
              <Avatar name={name} small showName />
            </button>
          ))}
        </div>
      )}
      <div className="peck-capture-row">
        <input
          ref={inputRef}
          type="text"
          className="peck-capture-input"
          value={text}
          onChange={(event) => onType(event.target.value, event.target.selectionStart ?? event.target.value.length)}
          onSelect={(event) => onCaret?.(event.currentTarget.selectionStart ?? event.currentTarget.value.length)}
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
  const [caret, setCaret] = useState(0);
  const input = useRef<HTMLInputElement>(null);
  const placeCaret = useRef<number | null>(null);
  useKeyboardInset();
  const state = useShownList(listKey);

  // After a name is taken, the caret goes behind it: set once the new text is in the field.
  useLayoutEffect(() => {
    if (placeCaret.current === null) return;
    input.current?.setSelectionRange(placeCaret.current, placeCaret.current);
    placeCaret.current = null;
  }, [text]);

  const word = markWord(text, caret);
  const suggestions =
    word && state.kind === 'found'
      ? namesStartingWith(
          heardNames(state.list.heard, [...state.list.full.open, ...state.list.full.closed], state.list.full.members, word.mark),
          word.typed,
        )
      : [];

  const pick = (name: string) => {
    if (!word) return;
    const next = replaceWord(text, word, name);
    placeCaret.current = next.caret;
    setText(next.text);
    setCaret(next.caret);
    setError(null);
    input.current?.focus();
  };

  const submit = () => {
    const outcome = captureOutcome(text);
    if (outcome.kind === 'nothing') return;
    if (outcome.kind === 'refused') {
      setError(outcome.sentence);
      return;
    }
    // Cleared and focused at once, not after the write: the next line may be typed while this one is kept.
    setText('');
    setCaret(0);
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
      onType={(next, at) => {
        setText(next);
        setCaret(at);
        setError(null);
      }}
      onCaret={setCaret}
      suggestions={suggestions}
      onPick={pick}
      onSubmit={submit}
      inputRef={input}
    />
  );
}
