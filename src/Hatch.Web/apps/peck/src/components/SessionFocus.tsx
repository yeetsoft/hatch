import type { MouseEvent } from 'react';
import type { TimeSession, WorkSessionFocusTodo } from '../keep/timeMonth';
import { timeWords } from '../lib/timeWords';
import { isPlainClick } from '../lib/plainClick';
import { todoPath } from '../lib/route';
import { go } from '../lib/useRoute';

/** One todo's line: a link to the todo for a named one, plain text for the one holding every todo the caller can no longer see. */
function FocusTodo({ todo }: { todo: WorkSessionFocusTodo | null }) {
  if (todo === null) return <>todos you can no longer see</>;

  const href = todoPath(todo.listKey, todo.key);
  return (
    <a
      className="peck-time-open"
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        go(href);
      }}
    >
      {todo.title}
    </a>
  );
}

/**
 * How much of a session was spent in Focus, and on which todos, most time first. Draws nothing where
 * the session has none. Adds nothing to the session's own hours: Focus and a session are counted apart.
 */
export function SessionFocus({ session }: { session: TimeSession }) {
  const focus = session.focus;
  if (focus === null) return null;

  return (
    <div className="peck-time-focus">
      <p className="peck-time-focus-total peck-count">{timeWords(focus.seconds)} in Focus</p>
      <ul className="peck-time-focus-todos">
        {focus.todos.map((entry, index) => (
          <li key={entry.todo?.key ?? `hidden-${index}`} className="peck-time-focus-todo peck-count">
            <FocusTodo todo={entry.todo} /> · {timeWords(entry.seconds)}
          </li>
        ))}
      </ul>
    </div>
  );
}
