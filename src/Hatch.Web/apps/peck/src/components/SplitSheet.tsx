import { useEffect, useRef, useState, type FormEvent, type Ref } from 'react';
import { keep, type ShownTodo } from '../keep';
import { splitOutcome, type SplitOutcome } from '../lib/splitOutcome';
import { Sheet } from './Sheet';

const TOO_LONG_ID = 'peck-split-too-long';

export type SplitBodyProps = {
  /** The todo's title as it stands, to tell whether the first one changed. */
  current: string;
  first: string;
  second: string;
  firstRef?: Ref<HTMLInputElement>;
  secondRef?: Ref<HTMLInputElement>;
  onFirst?: (value: string) => void;
  onSecond?: (value: string) => void;
  onSubmit?: (event: FormEvent) => void;
};

/** What the sheet reads from the two titles typed so far. Pure, so it can be read without opening the sheet. */
export const outcomeOf = (props: Pick<SplitBodyProps, 'current' | 'first' | 'second'>): SplitOutcome => splitOutcome(props.current, props.first, props.second);

/**
 * The form alone: the todo's own title, the second todo's title, and Split, off until both
 * say something and neither is too long. A title is one line, so each is an input; Enter in
 * either submits.
 */
export function SplitBody({ current, first, second, firstRef, secondRef, onFirst, onSecond, onSubmit }: SplitBodyProps) {
  const outcome = outcomeOf({ current, first, second });
  const tooLong = outcome.kind === 'refused';

  return (
    <form className="peck-form peck-split" onSubmit={onSubmit} noValidate>
      <label className="peck-field">
        <span className="peck-field-label">First</span>
        <input
          ref={firstRef}
          className="peck-input"
          type="text"
          name="first"
          autoComplete="off"
          value={first}
          aria-invalid={tooLong ? true : undefined}
          aria-describedby={tooLong ? TOO_LONG_ID : undefined}
          onChange={(event) => onFirst?.(event.target.value)}
        />
      </label>
      <label className="peck-field">
        <span className="peck-field-label">Second</span>
        <input
          ref={secondRef}
          className="peck-input"
          type="text"
          name="second"
          autoComplete="off"
          value={second}
          aria-invalid={tooLong ? true : undefined}
          aria-describedby={tooLong ? TOO_LONG_ID : undefined}
          onChange={(event) => onSecond?.(event.target.value)}
        />
      </label>
      {outcome.kind === 'refused' && (
        <p id={TOO_LONG_ID} role="alert" className="peck-field-error">
          {outcome.sentence}
        </p>
      )}
      <div className="peck-sheet-actions">
        <button type="submit" className="peck-button" disabled={outcome.kind !== 'split'}>
          Split
        </button>
      </div>
    </form>
  );
}

/**
 * The sheet behind Split: two titles over one todo. Saving makes the second todo through
 * the queue, right below the first, then renames the first where its title changed, so a
 * clash on that rename holds the rename and never the second todo. Both are kept on the
 * phone before the sheet shuts, so it works with no signal. The todo is named by its key,
 * which for one made here is the id of its make.
 */
export function SplitSheet({ todo, list, onClose }: { todo: ShownTodo; list: string; onClose: () => void }) {
  const [first, setFirst] = useState(todo.title);
  const [second, setSecond] = useState('');
  const saving = useRef(false);
  const secondField = useRef<HTMLInputElement>(null);

  // The dialog opens with the focus on Close; the second title is the one the person came to write.
  useEffect(() => {
    secondField.current?.focus();
  }, []);

  async function save(event: FormEvent) {
    event.preventDefault();
    const outcome = splitOutcome(todo.title, first, second);
    if (outcome.kind !== 'split' || saving.current) return;
    saving.current = true;
    try {
      await keep.change({ kind: 'make', list, fields: { title: outcome.second, splitFromKey: todo.key } });
      if (outcome.rename !== null) await keep.change({ kind: 'edit', todo: todo.key, fields: { title: { to: outcome.rename } } });
      // A split is itself a moment the person did something in focus (HA-3040).
      void keep.touchStretch().catch(() => {});
      onClose();
    } catch {
      // The phone no longer holds the todo (the list was left): there is nothing to split.
      saving.current = false;
      onClose();
    }
  }

  return (
    <Sheet title="Split this todo" onClose={onClose}>
      <SplitBody
        current={todo.title}
        first={first}
        second={second}
        secondRef={secondField}
        onFirst={(value) => setFirst(value.replace(/\s*[\r\n]+\s*/g, ' '))}
        onSecond={(value) => setSecond(value.replace(/\s*[\r\n]+\s*/g, ' '))}
        onSubmit={(event) => void save(event)}
      />
    </Sheet>
  );
}
