import { Fragment, useId, useLayoutEffect, useRef, useState } from 'react';
import { keep } from '../keep';
import type { MakeFields } from '../keep/changes';
import { captureOutcome, type CaptureOutcome } from '../lib/captureLine';
import type { ReadAsker } from '../lib/readLine';
import { heardNames, namesStartingWith, withMeetingPeople } from '../lib/heardNames';
import { markWord, replaceWord } from '../lib/markWord';
import { readLine, type Reading } from '../lib/readLine';
import { sortPlace } from '../lib/sortPlace';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { Avatar } from './Avatar';
import { CaptureChips } from './CaptureChips';

/** What the legend says each mark does, in the order it is drawn. */
export const LEGEND = [
  ['@', 'who asked'],
  ['→', 'who does it'],
  ['!', 'today'],
  ['#', 'ticket'],
  ['^', 'due'],
] as const;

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
  /** What the line sets, drawn as chips under the field. */
  read?: Reading;
  /** The moment a due date is said against. */
  now?: Date;
  /** The field has focus: the legend of the marks is drawn above it. */
  focused?: boolean;
  onFocus?: () => void;
  onBlur?: () => void;
}

/** The bar as drawn: one line, a `+`, and under them the sentence a refused line is told. Pure, given what `CaptureBar` holds. */
export function CaptureView({ text, error, onType, onSubmit, inputRef, onCaret, suggestions = [], onPick, read, now = new Date(), focused = false, onFocus, onBlur }: CaptureViewProps) {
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
      {focused && (
        <p className="peck-capture-legend">
          {LEGEND.map(([mark, words], index) => (
            <Fragment key={mark}>
              {index > 0 && ' '}
              <span className="peck-capture-legend-item">
                <b>{mark}</b> {words}
              </span>
            </Fragment>
          ))}
        </p>
      )}
      <div className="peck-capture-row">
        <input
          ref={inputRef}
          type="text"
          className="peck-capture-input"
          value={text}
          onChange={(event) => onType(event.target.value, event.target.selectionStart ?? event.target.value.length)}
          onFocus={onFocus}
          onBlur={onBlur}
          onSelect={(event) => onCaret?.(event.currentTarget.selectionStart ?? event.currentTarget.value.length)}
          placeholder="Add a todo"
          aria-label="Add a todo"
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          enterKeyHint="send"
          autoComplete="off"
        />
        <button
          type="submit"
          className="peck-capture-button"
          aria-label="Add"
          // The input keeps its focus, so the keyboard stays up and the legend stays while a line is sent.
          onPointerDown={(event) => event.preventDefault()}
        >
          <span aria-hidden="true">+</span>
        </button>
      </div>
      {read && <CaptureChips read={read} now={now} />}
      {error && (
        <p id={errorId} role="alert" className="peck-capture-error">
          {error}
        </p>
      )}
    </form>
  );
}

type Make = Extract<CaptureOutcome, { kind: 'make' }>;

/**
 * Queues the todo `made` describes: one `make` carrying every field the line
 * set. With `!`, the `place` and `today` that `sortPlace` builds follow it, in
 * order, putting the todo just under the last of today; the route has no
 * placement on a `make`. A follow-up that fails leaves the todo made, in the
 * inbox, which is where it would have gone without `!`. `make` is what makes
 * the todo: by default a plain `make` change; a meeting passes its own, which
 * notes the line on the meeting too.
 */
export async function queueCapture(
  queue: Pick<typeof keep, 'change' | 'shownList'>,
  listKey: string,
  made: Pick<Make, 'fields' | 'placeToday'>,
  make: (fields: MakeFields) => Promise<{ id: string }> = (fields) => queue.change({ kind: 'make', list: listKey, fields }),
): Promise<void> {
  const queued = await make(made.fields);
  if (!made.placeToday) return;
  try {
    const list = await queue.shownList(listKey);
    if (!list) return;
    for (const next of sortPlace(list.full, queued.id, 'today', null)) await queue.change(next);
  } catch {
    // The todo is kept; it stays in the inbox.
  }
}

/**
 * The capture bar, fixed to the foot of a list above the keyboard: a line and
 * Enter (or the `+`) make one todo, through the queue, so it shows at once
 * from the phone's own copy with no signal. The marks in the line set its
 * fields (`readLine`) and show as chips as they are typed; `!` places the todo
 * at the end of today, and without it the todo goes to the inbox. The field is
 * cleared and keeps its focus for the next line. A line with no title makes
 * nothing; one over the limit is refused with a sentence and left as typed.
 *
 * In a meeting (`meeting`) every todo says it came from the meeting, by kind
 * and name, and is asked by the person chosen as asking unless the line names
 * another; `keep.makeInMeeting` makes it and notes it on the meeting. The
 * meeting's people are offered first after `@`, and `@dana` takes the name
 * and login they were added with.
 */
export function CaptureBar({ listKey, meeting }: { listKey: string; meeting?: { name: string; asker?: ReadAsker; people?: readonly ReadAsker[] } }) {
  const [text, setText] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [caret, setCaret] = useState(0);
  const [focused, setFocused] = useState(false);
  const now = useNow();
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

  const namesFor = (mark: Parameters<typeof heardNames>[3]) => {
    if (state.kind !== 'found') return [];
    const heard = heardNames(state.list.heard, [...state.list.full.open, ...state.list.full.closed], state.list.full.members, mark);
    return mark === '@' && meeting?.people ? withMeetingPeople(heard, meeting.people) : heard;
  };
  const readAt = (line: string, at: Date) => readLine(line, namesFor('@'), state.kind === 'found' ? state.list.full.members : [], at);

  const word = markWord(text, caret);
  const suggestions = word ? namesStartingWith(namesFor(word.mark), word.typed) : [];
  const read = readAt(text, now);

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
    const typed = text;
    const outcome = captureOutcome(typed, readAt(typed, new Date()), meeting && { source: { kind: 'meeting', name: meeting.name }, askedBy: meeting.asker });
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
    void queueCapture(keep, listKey, outcome, meeting && ((fields) => keep.makeInMeeting(fields))).catch(() => {
      // Nothing of it was kept: the line goes back, marks and all, for the person to send again.
      setText((current) => (current === '' ? typed : current));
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
      read={read}
      now={now}
      focused={focused}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
    />
  );
}
