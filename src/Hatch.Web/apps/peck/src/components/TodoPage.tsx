import { useEffect, useState, type ReactNode } from 'react';
import { keep, type ShownTodo } from '../keep';
import { isOverdue } from '../lib/overdue';
import { formatDate } from '../lib/formatDate';
import { formatTime } from '../lib/formatTime';
import { listPath, todoPath } from '../lib/route';
import { renderMarkdown } from '../lib/renderMarkdown';
import { resolveTodo } from '../lib/todoRef';
import { trailWords } from '../lib/trailWords';
import { goBack } from '../lib/useRoute';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { Avatar } from './Avatar';
import { PeckMark } from './PeckMark';
import { sourceLabel } from './SourceMark';
import { StatusStrip } from './StatusStrip';

/** A ref that names no todo this phone holds, or a list the person is not in. */
export const todoNoticeFor = (ref: string): string => `${ref} isn’t a todo on this phone, or you’re not on its list.`;

const isWebLink = (link: string): boolean => /^https?:\/\//i.test(link);

function FieldRow({ label, children }: { label: string; children: ReactNode }) {
  return (
    <section className="peck-todo-field">
      <p className="peck-label">{label}</p>
      {children}
    </section>
  );
}

/** "You" for the owner, a name for anyone else, "Nobody yet" for a todo nobody has. */
function whoDoesIt(todo: ShownTodo, ownerName?: string): string {
  const name = todo.assignee?.name;
  if (!name) return 'Nobody yet';
  return name === ownerName ? 'You' : name;
}

/** Which it is, and when - a done todo's own `closedAt`, a dropped one's latest `status_changed` event, since it keeps none. Null while open. */
function closedWords(todo: ShownTodo): string | null {
  if (todo.state === 'open') return null;
  if (todo.state === 'done') return todo.closedAt ? `Done ${formatDate(todo.closedAt)}` : 'Done';
  const latest = [...todo.events].reverse().find((event) => event.kind === 'status_changed');
  return latest ? `Dropped ${formatDate(latest.at)}` : 'Dropped';
}

function AskedBy({ todo }: { todo: ShownTodo }) {
  if (!todo.askedBy && !todo.source) return <p>Nobody said</p>;

  return (
    <>
      <p className="peck-todo-asked-by">
        {todo.askedBy && <Avatar name={todo.askedBy.name || 'Someone'} showName small />}
        {todo.source && <span>{todo.askedBy ? ' · ' : ''}{sourceLabel(todo.source.kind)}</span>}
        {' · '}
        {formatDate(todo.createdAt)}
      </p>
      {todo.source?.quote && <blockquote className="peck-todo-quote">{todo.source.quote}</blockquote>}
      {todo.source?.link && isWebLink(todo.source.link) && (
        <p>
          <a href={todo.source.link} target="_blank" rel="noopener noreferrer">
            Open where it was asked
          </a>
        </p>
      )}
    </>
  );
}

function Talk({ todo }: { todo: ShownTodo }) {
  return (
    <section className="peck-todo-talk">
      <p className="peck-label">Talk</p>
      {todo.comments.length === 0 ? (
        <p className="peck-todo-talk-empty">Nothing said yet.</p>
      ) : (
        <ul className="peck-todo-comments">
          {todo.comments.map((comment) => (
            <li key={comment.id} className="peck-todo-comment">
              <p className="peck-todo-comment-meta">
                <Avatar name={comment.author} showName small />
                {' · '}
                <span className="peck-count">
                  {formatDate(comment.createdAt)} {formatTime(Date.parse(comment.createdAt))}
                </span>
              </p>
              {/* `renderMarkdown` sanitizes: see `lib/renderMarkdown.ts`. */}
              <div className="peck-markdown" dangerouslySetInnerHTML={{ __html: renderMarkdown(comment.body) }} />
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function Trail({ todo }: { todo: ShownTodo }) {
  const newestFirst = [...todo.events].reverse();
  return (
    <details className="peck-todo-trail">
      <summary className="peck-label">What happened</summary>
      {newestFirst.length === 0 ? (
        <p>Nothing recorded yet.</p>
      ) : (
        <ul className="peck-todo-trail-list">
          {newestFirst.map((event) => (
            <li key={event.id}>{trailWords(event)}</li>
          ))}
        </ul>
      )}
    </details>
  );
}

function CommentBar({ comment, onChange, onSend }: { comment: string; onChange: (text: string) => void; onSend: () => void }) {
  const canSend = comment.trim() !== '';

  return (
    <form
      className="peck-comment-bar"
      onSubmit={(event) => {
        event.preventDefault();
        if (canSend) onSend();
      }}
    >
      <textarea
        className="peck-comment-input"
        value={comment}
        onChange={(event) => onChange(event.target.value)}
        placeholder="Comment"
        aria-label="Comment"
        rows={1}
      />
      <button type="submit" className="peck-comment-send" disabled={!canSend}>
        Send
      </button>
    </form>
  );
}

export interface TodoBodyProps {
  todo: ShownTodo;
  listName: string;
  ownerName?: string;
  now: Date;
  comment: string;
  onCommentChange: (text: string) => void;
  onSend: () => void;
  onBack: () => void;
}

/**
 * Everything known about one todo, and the bar to comment on it: the bar
 * (Back, the list's name and the todo's own key), the egg and title, one row
 * each for who asked, the due date and who has it, Talk, and the trail, shut
 * at first. Pure, given what `TodoPage` has resolved - rendered the same with
 * no signal, since all of it is already on the phone.
 */
export function TodoBody({ todo, listName, ownerName, now, comment, onCommentChange, onSend, onBack }: TodoBodyProps) {
  const closed = closedWords(todo);
  const overdue = isOverdue(todo.dueAt, todo.state, now);

  return (
    <>
      <header className="peck-masthead peck-todo-masthead">
        <button type="button" className="peck-todo-back" onClick={onBack}>
          ‹ Back
        </button>
        <div className="peck-todo-masthead-text">
          <p className="peck-list-masthead-name">{listName}</p>
          {!todo.madeHere && <p className="peck-count peck-todo-key">{todo.key}</p>}
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-todo-page">
        <PeckMark className="peck-mark peck-todo-egg" size={32} />
        <h1 className="peck-headline">{todo.title}</h1>
        {closed && (
          <p className="peck-todo-closed" role="status">
            {closed}
          </p>
        )}

        <FieldRow label="Asked by">
          <AskedBy todo={todo} />
        </FieldRow>
        <FieldRow label="Due">
          <p className={overdue ? 'peck-todo-overdue' : undefined}>
            {todo.dueAt ? formatDate(todo.dueAt) : 'No date'}
            {overdue && ' · Overdue'}
          </p>
        </FieldRow>
        <FieldRow label="Who does it">
          <p>{whoDoesIt(todo, ownerName)}</p>
        </FieldRow>

        <Talk todo={todo} />
        <Trail todo={todo} />
      </main>
      <CommentBar comment={comment} onChange={onCommentChange} onSend={onSend} />
    </>
  );
}

/**
 * `/peck/lists/{list}/todos/{ref}`: the page for one todo, read whole from
 * what `keep` holds, with no call of its own for anything already there.
 * `ref` is the todo's key, or, for one made on this phone and not yet sent,
 * the id of the `make` that made it - `lib/todoRef.ts` follows either to the
 * same todo for as long as this page is open, so the key arriving never loses
 * the person's place.
 */
export function TodoPage({ list, todoRef }: { list: string; todoRef: string }) {
  const state = useShownList(list);
  const now = useNow();
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  const [comment, setComment] = useState('');
  useKeyboardInset();

  useEffect(() => {
    let live = true;
    void keep.owner().then((owner) => {
      if (live) setOwnerName(owner?.name);
    });
    return () => {
      live = false;
    };
  }, []);

  const todo = state.kind === 'found' ? resolveTodo(state.list, todoRef) : undefined;

  // The key arriving changes the address alone: this page keeps reading `todoRef`, which still resolves it (HA-3028).
  useEffect(() => {
    if (!todo || todo.key === todoRef) return;
    history.replaceState(history.state, '', todoPath(list, todo.key));
    // Only `todo.key` matters here; `todo` itself is a fresh object every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [todo?.key, todoRef, list]);

  if (state.kind === 'none' || (state.kind === 'found' && !todo)) {
    return (
      <main className="peck-page">
        <p role="alert" className="peck-list-notice">
          {todoNoticeFor(todoRef)}
        </p>
        <a className="peck-button" href="/peck/">
          Your lists
        </a>
      </main>
    );
  }

  if (!todo) return null; // Still loading: ListScreen draws the same way while it waits.

  return (
    <TodoBody
      todo={todo}
      listName={state.kind === 'found' ? state.list.full.name : ''}
      ownerName={ownerName}
      now={now}
      comment={comment}
      onCommentChange={setComment}
      onSend={() => {
        const trimmed = comment.trim();
        if (!trimmed) return;
        void keep.change({ kind: 'comment', todo: todo.key, body: trimmed });
        setComment('');
      }}
      onBack={() => goBack(listPath(list))}
    />
  );
}
