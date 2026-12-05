import type { What } from '../keep/changes';
import { formatTime } from '../lib/formatTime';
import { markWords, type MarkForm } from '../lib/todoMark';
import { useTodoMark } from '../lib/useTodoMark';

const FORM_WORDS: Record<MarkForm, string> = {
  'needs-you': 'needs you',
  sending: 'sending',
  'on-this-phone': 'on this phone',
  sent: 'sent',
};

/** The mark itself: where a todo stands in words, and beside it what was done and when, where that is known. */
export function Mark({ form, what, at, zone }: { form: MarkForm; what?: What; at?: number; zone?: string }) {
  return (
    // The strip says that Peck is sending; a mark in every row saying so again would drown it.
    <span className={`peck-todo-mark peck-todo-mark--${form}`} aria-live={form === 'sending' ? 'off' : undefined}>
      <span className="peck-pill">{FORM_WORDS[form]}</span>
      {what !== undefined && at !== undefined && (
        <span className="peck-todo-mark-latest">
          {markWords(what)} <span className="peck-count">{formatTime(at, zone)}</span>
        </span>
      )}
    </span>
  );
}

/**
 * The mark for the todo with the key `todo`; nothing where there is nothing to
 * say. `madeId` is for a todo made on this phone, as `useTodoMark` takes it.
 */
export function TodoMark({ todo, madeId }: { todo: string; madeId?: string }) {
  const mark = useTodoMark(todo, madeId);
  if (!mark) return null;
  return <Mark form={mark.form} what={mark.latest?.what} at={mark.latest?.at} />;
}
