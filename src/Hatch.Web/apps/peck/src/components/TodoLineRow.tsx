import { useState, type MouseEvent } from 'react';
import { keep } from '../keep';
import type { TodoLine } from '../keep/timeMonth';
import type { WorkOutcome } from '../keep/workSession';
import { outcomeSentence } from '../lib/clockWords';
import { isPlainClick } from '../lib/plainClick';
import { todoPath } from '../lib/route';
import { go } from '../lib/useRoute';

/**
 * One line of a session for a todo made or finished while it ran: **Made** or **Done**, the todo's title as a link
 * to it, and the time. A todo the person can no longer see reads as that, with no link, key or title. It is never
 * edited. With `session` and `onRemoved` it also has **Delete**, which asks once and says the todo stays.
 */
export function TodoLineRow({
  line,
  label,
  session,
  onRemoved,
  className = 'peck-note peck-todo-line',
}: {
  line: TodoLine;
  /** The time as the screen words it. */
  label: string;
  session?: string;
  onRemoved?: (id: string) => void;
  className?: string;
}) {
  const [view, setView] = useState<{ asking: boolean; busy: boolean; sentence: string | null }>({ asking: false, busy: false, sentence: null });
  const { asking, busy, sentence } = view;
  const word = line.kind === 'todo_made' ? 'Made' : 'Done';
  const deletable = session !== undefined && onRemoved !== undefined;

  async function remove() {
    if (busy || session === undefined || onRemoved === undefined) return;
    setView({ ...view, busy: true, sentence: null });
    const outcome = await keep.deleteNote(session, line.id).catch((): WorkOutcome => ({ kind: 'failed' }));
    const said = outcomeSentence('lineRemove', outcome);
    if (said !== null) {
      setView({ asking: true, busy: false, sentence: said });
      return;
    }
    onRemoved(line.id);
  }

  const todo = line.todo;
  const href = todo === null ? null : todoPath(todo.listKey, todo.key);

  return (
    <li className={className}>
      <time className="peck-note-time peck-count" dateTime={new Date(line.at).toISOString()}>
        {label}
      </time>
      <p className="peck-todo-line-text">
        {todo === null || href === null ? (
          <span className="peck-todo-line-unseen">{`${word} a todo you can no longer see`}</span>
        ) : (
          <>
            <strong className="peck-todo-line-word">{word}</strong>{' '}
            <a
              className="peck-todo-line-link"
              href={href}
              onClick={(event: MouseEvent<HTMLAnchorElement>) => {
                if (!isPlainClick(event)) return;
                event.preventDefault();
                go(href);
              }}
            >
              {todo.title}
            </a>
          </>
        )}
      </p>
      {deletable && !asking && (
        <div className="peck-note-actions">
          <button type="button" className="peck-button peck-button--quiet" onClick={() => setView({ asking: true, busy: false, sentence: null })}>
            Delete
          </button>
        </div>
      )}
      {deletable && asking && (
        <div className="peck-note-confirm" role="group" aria-label="Delete this line">
          <p>Delete this line? The todo stays.</p>
          <div className="peck-note-actions">
            <button type="button" className="peck-button" disabled={busy} onClick={() => void remove()}>
              Delete
            </button>
            <button type="button" className="peck-button peck-button--quiet" disabled={busy} onClick={() => setView({ asking: false, busy: false, sentence: null })}>
              Keep
            </button>
          </div>
        </div>
      )}
      {sentence !== null && (
        <p role="alert" className="peck-note-sentence">
          {sentence}
        </p>
      )}
    </li>
  );
}
