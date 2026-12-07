import { useEffect, useRef } from 'react';
import { dueDay, dueOutcome } from '../lib/dueEdit';
import { formatDate } from '../lib/formatDate';
import { openPicker } from '../lib/openPicker';

export interface DueFieldProps {
  dueAt: string | null;
  overdue: boolean;
  /** Saves `{ dueAt: { to } }`: a day as `YYYY-MM-DD`, or `''` to clear it. */
  onSave: (to: string) => void;
}

/**
 * The due date. A button says it and opens the phone's own date picker, which
 * is an `<input type="date">` kept in the page, hidden to the eye and still
 * there to a screen reader, so the browser draws its own picker. Clear takes the
 * date off. Each is one change, made as it is chosen.
 */
export function DueField({ dueAt, overdue, onSave }: DueFieldProps) {
  const input = useRef<HTMLInputElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const day = dueDay(dueAt);
  const words = dueAt ? formatDate(dueAt) : 'No date';

  const save = (picked: string) => {
    const outcome = dueOutcome(dueAt, picked);
    if (outcome.kind === 'save') onSave(outcome.to);
  };

  // The picker shut without a choice: the focus is the button's, as it is after a choice.
  useEffect(() => {
    const field = input.current;
    if (!field) return;
    const back = () => button.current?.focus();
    field.addEventListener('cancel', back);
    return () => field.removeEventListener('cancel', back);
  }, []);

  return (
    <div className="peck-due">
      <button
        ref={button}
        type="button"
        className={overdue ? 'peck-field-button peck-todo-overdue' : 'peck-field-button'}
        aria-haspopup="dialog"
        aria-label={`Due: ${words}${overdue ? ', overdue' : ''}. ${dueAt ? 'Change' : 'Pick a date'}`}
        onClick={() => input.current && openPicker(input.current)}
      >
        {words}
        {overdue && ' · Overdue'}
      </button>
      {dueAt && (
        <button type="button" className="peck-field-clear" onClick={() => save('')}>
          Clear
        </button>
      )}
      <input
        ref={input}
        type="date"
        className="peck-sr-only peck-due-input"
        aria-label="Due date"
        tabIndex={-1}
        value={day}
        onChange={(event) => {
          save(event.target.value);
          button.current?.focus();
        }}
      />
    </div>
  );
}
