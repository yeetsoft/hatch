import { Fragment, useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { keep } from '../keep';
import type { MakeFields } from '../keep/changes';
import { captureOutcome, type CaptureOutcome } from '../lib/captureLine';
import type { ReadAsker } from '../lib/readLine';
import { heardNames, namesStartingWith, withMeetingPeople } from '../lib/heardNames';
import { markWord, replaceWord } from '../lib/markWord';
import { readLine, type Reading } from '../lib/readLine';
import { findRepeat, repeatBody, timesAsked, wordsKey } from '../lib/repeatAsk';
import { sortPlace } from '../lib/sortPlace';
import { resolveTodo } from '../lib/todoRef';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { Avatar } from './Avatar';
import { CaptureChips } from './CaptureChips';
import { RepeatCard, type RepeatMatch } from './RepeatCard';

/** How long the line must rest, with no typing, before the card for a repeat ask shows. */
export const REPEAT_PAUSE_MS = 400;

/** How long the line saying an ask was counted stays under the bar. */
export const COUNTED_MS = 4000;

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
  /** The todo already on the list that the line asks for again: the card is drawn above the bar. */
  repeat?: RepeatMatch;
  /** Count the line as that todo asked again. */
  onCount?: () => void;
  /** Add the line as a new todo anyway. */
  onAddNew?: () => void;
  /** Escape: closes the card and keeps the line. */
  onEscape?: () => void;
  /** What was just counted, said under the bar. */
  status?: string | null;
}

/** The bar as drawn: one line, a `+`, and under them the sentence a refused line is told. Pure, given what `CaptureBar` holds. */
export function CaptureView({ text, error, onType, onSubmit, inputRef, onCaret, suggestions = [], onPick, read, now = new Date(), focused = false, onFocus, onBlur, repeat, onCount, onAddNew, onEscape, status }: CaptureViewProps) {
  const errorId = useId();
  return (
    <form
      className="peck-capture-bar"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit();
      }}
    >
      {repeat && <RepeatCard match={repeat} onCount={() => onCount?.()} onAddNew={() => onAddNew?.()} />}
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
          onKeyDown={(event) => {
            if (event.key === 'Escape' && repeat) {
              event.preventDefault();
              onEscape?.();
            }
          }}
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
      {status && (
        <p role="status" className="peck-capture-status">
          {status}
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
    if (!list) {
      console.warn('Peck could not finish placing a todo captured with "!": the phone does not hold its list; it stays in the inbox.');
      return;
    }
    // The sender may have sent the make already, which renames its id to the key Hatch answered it under.
    const todo = resolveTodo(list, queued.id)?.key ?? queued.id;
    for (const next of sortPlace(list.full, todo, 'today', null)) await queue.change(next);
  } catch (error) {
    // The todo is kept; it stays in the inbox. Said aloud, so a page that shows no chip says why.
    console.warn('Peck could not finish placing a todo captured with "!"; it stays in the inbox.', error);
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
 *
 * A line whose words match an open todo of the list (`findRepeat`, from the
 * phone's own copy) shows a card once the line has rested `REPEAT_PAUSE_MS`.
 * Count it writes a repeat-ask comment on that todo and clears the line; Add as
 * new, and Escape, decline the match for as long as the line's words stay the
 * same, and Add as new makes the todo. Enter with the card showing counts it;
 * Enter with a match not yet shown only shows the card.
 */
export function CaptureBar({ listKey, meeting }: { listKey: string; meeting?: { name: string; asker?: ReadAsker; people?: readonly ReadAsker[] } }) {
  const [text, setText] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [caret, setCaret] = useState(0);
  const [focused, setFocused] = useState(false);
  // The words the line had when it last rested, the words last declined, and what was last counted.
  const [settled, setSettled] = useState<string | null>(null);
  const [declined, setDeclined] = useState<string | null>(null);
  const [status, setStatus] = useState<string | null>(null);
  const statusTimer = useRef<ReturnType<typeof setTimeout>>(undefined);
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

  // The card follows the line's rest: any typing hides it at once, and it comes back after the pause.
  useEffect(() => {
    setSettled(null);
    const timer = setTimeout(() => setSettled(wordsKey(readAt(text, new Date()).title)), REPEAT_PAUSE_MS);
    return () => clearTimeout(timer);
    // Only typing restarts the pause: the line is read when it rests.
  }, [text]);
  useEffect(() => () => clearTimeout(statusTimer.current), []);

  const repeatFor = (title: string) => {
    const key = wordsKey(title);
    if (state.kind !== 'found' || key === '' || key === declined) return undefined;
    return findRepeat(title, state.list.full.open);
  };

  const word = markWord(text, caret);
  const suggestions = word ? namesStartingWith(namesFor(word.mark), word.typed) : [];
  const read = readAt(text, now);
  const lineKey = wordsKey(read.title);
  const match = settled !== null && settled === lineKey ? repeatFor(read.title) : undefined;

  const pick = (name: string) => {
    if (!word) return;
    const next = replaceWord(text, word, name);
    placeCaret.current = next.caret;
    setText(next.text);
    setCaret(next.caret);
    setError(null);
    input.current?.focus();
  };

  /** Counts the line as `todo` asked again: the line is cleared and kept, and goes back if nothing was kept. */
  const count = (todo: NonNullable<typeof match>, typed: string, reading: Reading) => {
    const askedBy = reading.askedBy ?? meeting?.asker;
    const repeat = { ...(askedBy && { askedBy: { name: askedBy.name, ...(askedBy.personId && { personId: askedBy.personId }) } }), ...(meeting && { meeting: meeting.name }) };
    const asked = timesAsked(todo) + 1;
    setText('');
    setCaret(0);
    setError(null);
    input.current?.focus();
    const kept = meeting
      ? keep.countInMeeting({ todo: todo.key, title: reading.title, repeat })
      : keep.change({ kind: 'comment', todo: todo.key, body: repeatBody(repeat), repeat });
    kept.then(
      () => {
        setStatus(`Counted on “${todo.title}” · asked ${asked} times`);
        clearTimeout(statusTimer.current);
        statusTimer.current = setTimeout(() => setStatus(null), COUNTED_MS);
      },
      () => setText((current) => (current === '' ? typed : current)),
    );
  };

  /** `anyway` is Add as new: the todo is made from the line though it matches, and the match is declined. */
  const submit = (anyway = false) => {
    const typed = text;
    const reading = readAt(typed, new Date());
    const outcome = captureOutcome(typed, reading, meeting && { source: { kind: 'meeting', name: meeting.name }, askedBy: meeting.asker });
    if (outcome.kind === 'nothing') return;
    if (outcome.kind === 'refused') {
      setError(outcome.sentence);
      return;
    }
    if (anyway) {
      setDeclined(wordsKey(reading.title));
    } else {
      const found = repeatFor(reading.title);
      if (found) {
        // Counted only once seen: a match the pause has not shown yet is shown, and nothing is filed or counted.
        if (settled === wordsKey(reading.title)) count(found, typed, reading);
        else setSettled(wordsKey(reading.title));
        return;
      }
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
        // A change of words, a cleared line included, forgets what was declined.
        if (wordsKey(readAt(next, new Date()).title) !== declined) setDeclined(null);
        setText(next);
        setCaret(at);
        setError(null);
      }}
      onCaret={setCaret}
      suggestions={suggestions}
      onPick={pick}
      onSubmit={() => submit()}
      repeat={match && { title: match.title, askedBy: match.askedBy?.name ?? null, times: timesAsked(match) }}
      onCount={() => match && count(match, text, read)}
      onAddNew={() => submit(true)}
      onEscape={() => setDeclined(lineKey)}
      status={status}
      inputRef={input}
      read={read}
      now={now}
      focused={focused}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
    />
  );
}
