import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { keep, type ShownTodo } from '../keep';
import { formatDate } from '../lib/formatDate';
import { formatTime } from '../lib/formatTime';
import { readLook, writeLook, type Look } from '../lib/focusLook';
import { topTodo } from '../lib/focusTodo';
import { shapeList } from '../lib/listShape';
import { renderMarkdown } from '../lib/renderMarkdown';
import { focusPath, listPath, todoPath } from '../lib/route';
import { resolveTodo } from '../lib/todoRef';
import { useClosing } from '../lib/useClosing';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useNow } from '../lib/useNow';
import { goBack } from '../lib/useRoute';
import { useShownList } from '../lib/useShownList';
import { useTodoActions, type TodoAction } from '../lib/useTodoActions';
import { Avatar } from './Avatar';
import { noticeFor } from './ListScreen';
import { SourceMark, sourceLabel } from './SourceMark';
import { StatusStrip } from './StatusStrip';
import { FocusMenu } from './FocusMenu';
import { closedWords, todoNoticeFor } from './TodoPage';
import { UndoBar } from './UndoBar';

/** What Focus says when nothing above the line is the person's to do. */
export const NOTHING_TO_FOCUS_ON = 'Nothing above your line is yours to do right now.';

/** `From a meeting` read mid-sentence: `from a meeting`. */
const midSentence = (words: string): string => words.charAt(0).toLowerCase() + words.slice(1);

/**
 * Who asked and where it came from, with the day, saying only what there is:
 * `Dana asked, from a meeting, 2 Dec 2026`, `From email, 2 Dec 2026`, or, with
 * neither, `Added 2 Dec 2026`.
 */
function Asked({ todo }: { todo: ShownTodo }) {
  const day = formatDate(todo.createdAt);
  const where = todo.source ? sourceLabel(todo.source.kind) : null;

  if (!todo.askedBy) {
    return (
      <p className="peck-focus-asked">
        {todo.source && <SourceMark kind={todo.source.kind} className="peck-focus-source" />}
        <span>{where ? `${where}, ${day}` : `Added ${day}`}</span>
      </p>
    );
  }

  return (
    <p className="peck-focus-asked">
      <Avatar name={todo.askedBy.name} showName small />
      <span>{`asked${where ? `, ${midSentence(where)}` : ''}, ${day}`}</span>
    </p>
  );
}

/**
 * The todo's comments, oldest first, each with its time, and its day when that
 * is not today. Every kind is here: a note logged in Focus is a comment like the
 * rest, so none is filtered out.
 */
function Progress({ todo, now }: { todo: ShownTodo; now: Date }) {
  const today = formatDate(now.toISOString());
  const oldestFirst = [...todo.comments].sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt));

  return (
    <section className="peck-focus-progress" aria-labelledby="peck-focus-progress-label">
      <h2 id="peck-focus-progress-label" className="peck-label">
        Progress
      </h2>
      {oldestFirst.length > 0 && (
        <ul className="peck-focus-notes">
          {oldestFirst.map((comment) => {
            const day = formatDate(comment.createdAt);
            return (
              <li key={comment.id} className="peck-focus-note">
                <p className="peck-focus-note-when peck-count">
                  {day !== today && <span className="peck-focus-note-day">{day}</span>}
                  <time dateTime={comment.createdAt}>{formatTime(Date.parse(comment.createdAt))}</time>
                </p>
                <div className="peck-focus-note-text">
                  <span className="peck-sr-only">{`${comment.author}: `}</span>
                  {/* `renderMarkdown` sanitizes: see `lib/renderMarkdown.ts`. */}
                  <div className="peck-markdown" dangerouslySetInnerHTML={{ __html: renderMarkdown(comment.body) }} />
                </div>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}

function NoteBar({ note, onChange, onLog }: { note: string; onChange: (text: string) => void; onLog: () => void }) {
  const canLog = note.trim() !== '';

  return (
    <form
      className="peck-focus-log"
      onSubmit={(event) => {
        event.preventDefault();
        if (canLog) onLog();
      }}
    >
      <textarea
        className="peck-focus-log-input"
        value={note}
        onChange={(event) => onChange(event.target.value)}
        placeholder="What moved?"
        aria-label="What moved?"
        rows={1}
      />
      <button type="submit" className="peck-focus-log-button" disabled={!canLog}>
        Log
      </button>
    </form>
  );
}

/**
 * The row of ways out: each action of the one list, as a button, with the
 * reason beside any that is off. Draws nothing for an empty list, so an empty
 * row takes no room.
 */
export function Ways({ actions }: { actions: readonly TodoAction[] }) {
  if (actions.length === 0) return null;

  const off = actions.filter((action) => action.disabledWhy !== undefined);
  const said = actions.find((action) => action.announce !== undefined)?.announce ?? '';
  return (
    <div className="peck-focus-ways-block">
      <div className="peck-focus-ways">
        {actions.map((action) => (
          <button
            key={action.id}
            type="button"
            className="peck-focus-way"
            disabled={action.disabledWhy !== undefined}
            aria-describedby={action.disabledWhy !== undefined ? `peck-focus-why-${action.id}` : undefined}
            onClick={action.run}
          >
            {action.label}
          </button>
        ))}
      </div>
      {off.map((action) => (
        <p key={action.id} id={`peck-focus-why-${action.id}`} className="peck-focus-why">
          {action.disabledWhy}
        </p>
      ))}
      <p className="peck-sr-only" role="status">
        {said}
      </p>
    </div>
  );
}

/** The top of the screen: the close button, the word Focus, and the menu at the right. */
function FocusBar({ onClose, menu }: { onClose: () => void; menu?: ReactNode }) {
  return (
    <header className="peck-focus-bar">
      <button type="button" className="peck-focus-close" aria-label="Close" onClick={onClose}>
        <svg width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
          <path d="M4 4l12 12M16 4L4 16" fill="none" stroke="currentColor" strokeWidth="2.25" strokeLinecap="round" />
        </svg>
      </button>
      <p className="peck-focus-word">Focus</p>
      {menu}
    </header>
  );
}

export interface FocusBodyProps {
  todo: ShownTodo;
  now: Date;
  /** What can be done to the todo: the one list the todo's page reads too. */
  actions: readonly TodoAction[];
  note: string;
  onNoteChange: (text: string) => void;
  /** Logs the note as a comment. Never called for a blank one. */
  onLog: () => void;
  onClose: () => void;
  /** The menu at the bar's right: `FocusScreen` passes its own. Nothing is drawn there without one. */
  menu?: ReactNode;
}

/**
 * One todo on a screen of its own: a close button and the word Focus, then who
 * asked and where it came from, the title, the quote, what has moved so far and
 * the box to say what moved now, with the row of ways out last. Pure, given what
 * `FocusScreen` has resolved, so it draws the same with no signal.
 */
export function FocusBody({ todo, now, actions, note, onNoteChange, onLog, onClose, menu }: FocusBodyProps) {
  const closed = closedWords(todo);
  const quote = todo.source?.quote ?? null;

  return (
    <>
      <FocusBar onClose={onClose} menu={menu} />
      <StatusStrip />
      <main className="peck-focus-page">
        <Asked todo={todo} />
        <h1 className="peck-focus-title">{todo.title}</h1>
        {closed && (
          <p className="peck-focus-closed" role="status">
            {closed}
          </p>
        )}
        {quote && <blockquote className="peck-focus-quote">{`“${quote}”`}</blockquote>}
        <Progress todo={todo} now={now} />
        <NoteBar note={note} onChange={onNoteChange} onLog={onLog} />
        <Ways actions={actions} />
      </main>
    </>
  );
}

/**
 * What Focus draws where there is no todo to draw: a sentence, and the way back.
 * `role="status"`, since for the bare address it can appear after the page does.
 */
function FocusNothing({ list, children }: { list: string; children: string }) {
  return (
    <main className="peck-focus-page">
      <p role="status" className="peck-focus-nothing">
        {children}
      </p>
      <a className="peck-focus-back" href={listPath(list)}>
        Back to the list
      </a>
    </main>
  );
}

/**
 * `/peck/lists/{list}/focus` and `/peck/lists/{list}/focus/{ref}`: one todo
 * of a list on a screen of its own, read from what `keep` holds with no call
 * of its own, and written back through its queue, so it works with no signal.
 * With no `ref` it is the list's top todo - the first above the person's line
 * that is theirs or nobody's - found afresh on every render, and the address
 * is left as it is. With a `ref` it is that todo: its key, or, for one made on
 * this phone and not yet sent, the id of its make, followed to the same todo
 * once the key arrives (the address is then rewritten to the key, as the todo's
 * page does).
 *
 * Whatever the person does to the todo from the row of ways out holds it on
 * screen: a todo dropped here stays, saying Dropped, instead of giving way to
 * the one under it. Moving on is the next story's.
 */
export function FocusScreen({ list, todoRef }: { list: string; todoRef?: string }) {
  const state = useShownList(list);
  const now = useNow();
  const [owner, setOwner] = useState<{ name: string | undefined } | null>(null);
  const [note, setNote] = useState('');
  const [held, setHeld] = useState<string | null>(null);
  // The look the person chose, kept on this phone: not per list, and never sent anywhere.
  const [look, setLook] = useState<Look>(readLook);
  useKeyboardInset();
  const full = state.kind === 'found' ? state.list.full : null;
  const closing = useClosing(full);

  useEffect(() => {
    let live = true;
    void keep.owner().then((one) => {
      if (live) setOwner({ name: one?.name });
    });
    return () => {
      live = false;
    };
  }, []);

  // The whole screen wears the chosen look whatever the device says. The root carries it; so does the page, so the body behind it, the overscroll and the notch match. Leaving takes it off the page, which keeps the rest of Peck on the device.
  useEffect(() => {
    document.documentElement.setAttribute('data-look', look);
    return () => document.documentElement.removeAttribute('data-look');
  }, [look]);

  const menu = (
    <FocusMenu
      look={look}
      onPick={(chosen) => {
        setLook(chosen);
        writeLook(chosen);
      }}
    />
  );

  const shape = useMemo(() => (full ? shapeList(full, now) : null), [full, now]);

  let todo: ShownTodo | undefined;
  if (state.kind === 'found') {
    if (todoRef !== undefined) todo = resolveTodo(state.list, todoRef);
    else if (held !== null) todo = resolveTodo(state.list, held);
    else if (shape && owner) todo = topTodo(shape, owner.name);
  }

  const actions = useTodoActions({ todo, list, closing });
  // On the bare address, the first thing done to the top todo holds it where it is.
  const heldActions = actions.map((action) => ({
    ...action,
    run: () => {
      if (todoRef === undefined && todo) setHeld(todo.key);
      action.run();
    },
  }));

  // The key arriving changes the address alone: this screen keeps reading `todoRef`, which still resolves it.
  useEffect(() => {
    if (todoRef === undefined || !todo || todo.key === todoRef) return;
    history.replaceState(history.state, '', focusPath(list, todo.key));
    // Only `todo.key` matters here; `todo` itself is a fresh object every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [todo?.key, todoRef, list]);

  const root = (children: ReactNode) => (
    <div className="peck-focus" data-look={look}>
      {children}
    </div>
  );

  if (state.kind === 'none' || (state.kind === 'found' && todoRef !== undefined && !todo)) {
    return root(
      <main className="peck-focus-page">
        <p role="alert" className="peck-focus-nothing">
          {todoRef === undefined ? noticeFor(list) : todoNoticeFor(todoRef)}
        </p>
        <a className="peck-focus-back" href="/peck/">
          Your lists
        </a>
      </main>,
    );
  }

  // Still loading, or the owner's name not yet read: the top todo depends on it, and the wrong one is never drawn first.
  if (state.kind === 'loading' || (todoRef === undefined && !owner)) return root(<StatusStrip />);

  if (!todo) {
    return root(
      <>
        <FocusBar onClose={() => goBack(listPath(list))} menu={menu} />
        <StatusStrip />
        <FocusNothing list={list}>{NOTHING_TO_FOCUS_ON}</FocusNothing>
      </>,
    );
  }

  return root(
    <>
      <FocusBody
        todo={todo}
        now={now}
        actions={heldActions}
        note={note}
        onNoteChange={setNote}
        onLog={() => {
          const body = note.trim();
          if (!body) return;
          void keep.change({ kind: 'comment', todo: todo.key, body });
          setNote('');
        }}
        onClose={() => goBack(todoRef !== undefined ? todoPath(list, todo.key) : listPath(list))}
        menu={menu}
      />
      <UndoBar what={closing.offer?.what} title={closing.offer?.title ?? null} onUndo={closing.undo} />
    </>,
  );
}
