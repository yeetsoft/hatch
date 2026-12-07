import { memo, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { keep, type ShownTodo } from '../keep';
import type { ListMember, TodoComment } from '../keep/types';
import { isDraft } from '../lib/drafts';
import { formatDate } from '../lib/formatDate';
import { clockWords, readClock, stretchOn, type Clock } from '../lib/focusClock';
import { formatTime } from '../lib/formatTime';
import { setOutcome } from '../lib/focusOutcome';
import { readLook, writeLook, type Look } from '../lib/focusLook';
import { closedSentence, focusPosition, nextTodo, topTodo } from '../lib/focusTodo';
import { shapeList } from '../lib/listShape';
import type { MyAgent } from '../lib/myAgent';
import { renderMarkdown } from '../lib/renderMarkdown';
import { focusPath, listPath, todoPath } from '../lib/route';
import { waitChange, waitingOn } from '../lib/ticketSearch';
import { resolveTodo } from '../lib/todoRef';
import { timeWords } from '../lib/timeWords';
import { useClosing } from '../lib/useClosing';
import { useFocusBack } from '../lib/useFocusBack';
import { useDraftSent } from '../lib/useDraftSent';
import { useHandOff } from '../lib/useHandOff';
import { useClockOn } from '../lib/useClockOn';
import { useHatchIt } from '../lib/useHatchIt';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useNow } from '../lib/useNow';
import { useOwed } from '../lib/useOwed';
import { useSecond } from '../lib/useSecond';
import { useStanding } from '../lib/useStanding';
import { useStretch } from '../lib/useStretch';
import { goBack, replace } from '../lib/useRoute';
import { useShownList } from '../lib/useShownList';
import { useTodoActions, type TodoAction } from '../lib/useTodoActions';
import { AgentMark } from './AgentMark';
import { AskAgentSheet } from './AskAgentSheet';
import { Avatar } from './Avatar';
import { ClockSwitch } from './ClockSwitch';
import { DraftCard } from './DraftCard';
import { HandOffSheet } from './HandOffSheet';
import { HatchItSheet } from './HatchItSheet';
import { noticeFor } from './ListScreen';
import { SourceMark, sourceLabel } from './SourceMark';
import { SplitSheet } from './SplitSheet';
import { StatusStrip } from './StatusStrip';
import { FocusMenu } from './FocusMenu';
import { closedWords, todoNoticeFor } from './TodoPage';
import { UndoBar } from './UndoBar';
import { WaitOnItSheet } from './WaitOnItSheet';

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
 * rest, so none is filtered out. An agent's draft is the card the todo's page
 * draws, under its time and across the whole width.
 */
const Progress = memo(function Progress({
  todo,
  now,
  members,
  ownerName,
  onSent,
}: {
  todo: ShownTodo;
  now: Date;
  members?: readonly ListMember[];
  ownerName?: string;
  onSent?: (comment: TodoComment) => void;
}) {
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
            const draft = isDraft(comment);
            return (
              <li key={comment.id} className={draft ? 'peck-focus-note peck-focus-note--draft' : 'peck-focus-note'}>
                <p className="peck-focus-note-when peck-count">
                  {day !== today && <span className="peck-focus-note-day">{day}</span>}
                  <time dateTime={comment.createdAt}>{formatTime(Date.parse(comment.createdAt))}</time>
                </p>
                {draft ? (
                  <DraftCard todo={todo} comment={comment} members={members} ownerName={ownerName} onSent={onSent} />
                ) : (
                  <div className="peck-focus-note-text">
                    <span className="peck-sr-only">{`${comment.author}: `}</span>
                    {/* `renderMarkdown` sanitizes: see `lib/renderMarkdown.ts`. */}
                    <div className="peck-markdown" dangerouslySetInnerHTML={{ __html: renderMarkdown(comment.body) }} />
                  </div>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
});

/**
 * The clock: this sitting in large type, the time on the todo in all under it, and at the right the
 * button that pauses it, or, while it is paused, resumes it. The time is not announced each second.
 */
function ClockCard({ clock, paused, onPause, onResume }: { clock: Clock; paused: boolean; onPause: () => void; onResume: () => void }) {
  return (
    <section className="peck-focus-clock" aria-label="Time on this todo" data-paused={paused ? 'true' : undefined}>
      <div className="peck-focus-clock-read">
        <p className="peck-focus-clock-time peck-count" aria-live="off">
          {clockWords(clock.sitting)}
        </p>
        <p className="peck-focus-clock-total">{`this sitting · ${timeWords(clock.total)} on it in all`}</p>
      </div>
      {paused ? (
        <button type="button" className="peck-focus-clock-button peck-focus-clock-resume" onClick={onResume}>
          Resume
        </button>
      ) : (
        <button type="button" className="peck-focus-clock-button" aria-label="Pause" onClick={onPause}>
          <svg width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
            <path d="M6 3.5v13M14 3.5v13" fill="none" stroke="currentColor" strokeWidth="3.25" strokeLinecap="round" />
          </svg>
        </button>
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
 * Between the note box and the row of ways out: a dashed box offering to ask the
 * person's own agent, drawn only where `FocusScreen` passes one. `onAsk` opens
 * the sheet; the control pressed gets the focus back when it shuts.
 */
function AgentBox({ noSignal, onAsk }: { noSignal: boolean; onAsk: (from: HTMLElement) => void }) {
  return (
    <div className="peck-focus-agent">
      <AgentMark className="peck-focus-agent-mark" />
      <p className="peck-focus-agent-heading">Ask your agent</p>
      <p className="peck-focus-agent-line">It drafts when you run it. You read it before anyone does.</p>
      {noSignal && <p className="peck-focus-agent-why">No signal. Your agent is told when this phone has signal.</p>}
      <button type="button" className="peck-focus-agent-button" onClick={(event) => onAsk(event.currentTarget)}>
        Draft it
      </button>
    </div>
  );
}

/**
 * What confirming the hand-off sheet does, in order: hold the hand-off, end the
 * stretch on the todo (it is no longer the person's, so the clock stops here as
 * it does for every other way out), then move focus on. Apart from the screen so
 * the order can be tested without a DOM.
 */
export function handOffFrom({
  hold,
  endStretch,
  moveOn,
  next,
  done,
}: {
  hold: () => void;
  endStretch: () => void;
  moveOn: (to: ShownTodo | undefined, done: number) => void;
  next: ShownTodo | undefined;
  done: number;
}) {
  hold();
  endStretch();
  moveOn(next, done);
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
            onClick={(event) => action.run(event.currentTarget)}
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

/** Which one this is among today's, as `2 of 4 today`. */
const countWords = (position: { n: number; of: number }): string => `${position.n} of ${position.of} today`;

/** The top of the screen: the close button, the word Focus, which one this is for a todo above the line, and the menu at the right. */
function FocusBar({ onClose, position = null, menu }: { onClose: () => void; position?: { n: number; of: number } | null; menu?: ReactNode }) {
  return (
    <header className="peck-focus-bar">
      <button type="button" className="peck-focus-close" aria-label="Close" onClick={onClose}>
        <svg width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
          <path d="M4 4l12 12M16 4L4 16" fill="none" stroke="currentColor" strokeWidth="2.25" strokeLinecap="round" />
        </svg>
      </button>
      <p className="peck-focus-word">Focus</p>
      <div className="peck-focus-end">
        {position && <p className="peck-focus-count peck-count">{countWords(position)}</p>}
        {menu}
      </div>
    </header>
  );
}

/**
 * The foot: a line naming the next todo, or saying this is the last, and under
 * it the buttons. An open todo has Done, wide and in the accent, with Not now
 * beside it. A closed one has neither, since there is nothing left to do to it:
 * one button moves on, or, with nothing next, back to the list.
 */
function FocusFoot({ closed, next, onDone, onNotNow, onNext }: { closed: boolean; next: string | null; onDone: () => void; onNotNow: () => void; onNext: () => void }) {
  return (
    <footer className="peck-focus-foot">
      <p className="peck-focus-next">{next !== null ? `Next: ${next}` : 'Last one.'}</p>
      <div className="peck-focus-foot-row">
        {closed ? (
          <button type="button" className="peck-focus-done" onClick={onNext}>
            {next !== null ? 'Next' : 'Back to the list'}
          </button>
        ) : (
          <>
            <button type="button" className="peck-focus-done" onClick={onDone}>
              Done
            </button>
            <button type="button" className="peck-focus-notnow" onClick={onNotNow}>
              Not now
            </button>
          </>
        )}
      </div>
    </footer>
  );
}

export interface FocusBodyProps {
  todo: ShownTodo;
  now: Date;
  /** The list's people, and the person's own name, for whose agent wrote a draft. */
  members?: readonly ListMember[];
  ownerName?: string;
  /** Says a draft on the todo was sent. Without it the draft cards have no such button. */
  onDraftSent?: (comment: TodoComment) => void;
  /** What can be done to the todo: the one list the todo's page reads too. */
  actions: readonly TodoAction[];
  note: string;
  onNoteChange: (text: string) => void;
  /** Logs the note as a comment. Never called for a blank one. */
  onLog: () => void;
  onClose: () => void;
  /** Which one this is among today's, for the bar; null for a todo that is not above the line. */
  position: { n: number; of: number } | null;
  /** The title of the todo Done and Not now move on to, for the foot; null where there is none. */
  next: string | null;
  /** Why a todo closed elsewhere is closed, in a sentence; null otherwise. */
  closedWhy: string | null;
  /** Marks the todo done, then moves on. */
  onDone: () => void;
  /** Moves on, changing nothing of the todo. */
  onNotNow: () => void;
  /** Moves on from a todo that is already closed. */
  onNext: () => void;
  /** The person's own agent in this list; the box is drawn only where `FocusScreen` passes one. */
  agent?: MyAgent | null;
  /** Whether the phone has no signal, for the box's words while it is set. */
  noSignal?: boolean;
  /** Opens the sheet to ask the agent; the control pressed gets the focus back. Only called where `agent` is passed. */
  onAsk?: (from: HTMLElement) => void;
  /** The menu at the bar's right: `FocusScreen` passes its own. Nothing is drawn there without one. */
  menu?: ReactNode;
  /** What the clock card reads; null where the clock is not known or the todo is closed, and no card is drawn. */
  clock?: Clock | null;
  /** Whether the clock is paused, so the card offers Resume in place of Pause. */
  paused?: boolean;
  onPause?: () => void;
  onResume?: () => void;
}

/**
 * One todo on a screen of its own: a close button, the word Focus and which one this is, then who
 * asked and where it came from, the title, the quote, what has moved so far and
 * the box to say what moved now, the row of ways out, and at the foot Done and Not now. Pure, given what
 * `FocusScreen` has resolved, so it draws the same with no signal.
 */
export function FocusBody({
  todo,
  now,
  members,
  ownerName,
  onDraftSent,
  actions,
  note,
  onNoteChange,
  onLog,
  onClose,
  position,
  next,
  closedWhy,
  onDone,
  onNotNow,
  onNext,
  agent = null,
  noSignal = false,
  onAsk,
  menu,
  clock = null,
  paused = false,
  onPause = () => {},
  onResume = () => {},
}: FocusBodyProps) {
  const closed = closedWords(todo);
  const quote = todo.source?.quote ?? null;

  return (
    <>
      <FocusBar onClose={onClose} position={position} menu={menu} />
      <StatusStrip />
      <main className="peck-focus-page">
        <Asked todo={todo} />
        <h1 className="peck-focus-title">{todo.title}</h1>
        {closed && (
          <p className="peck-focus-closed" role="status">
            {closed}
          </p>
        )}
        {closedWhy && (
          <p className="peck-focus-closed" role="status">
            {closedWhy}
          </p>
        )}
        {quote && <blockquote className="peck-focus-quote">{`“${quote}”`}</blockquote>}
        {clock && <ClockCard clock={clock} paused={paused} onPause={onPause} onResume={onResume} />}
        <Progress todo={todo} now={now} members={members} ownerName={ownerName} onSent={onDraftSent} />
        <NoteBar note={note} onChange={onNoteChange} onLog={onLog} />
        {agent && onAsk && <AgentBox noSignal={noSignal} onAsk={onAsk} />}
        <Ways actions={actions} />
      </main>
      <FocusFoot closed={todo.state !== 'open'} next={next} onDone={onDone} onNotNow={onNotNow} onNext={onNext} />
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
 * screen: a todo dropped here stays, saying Dropped, until they press Next.
 * Done and Not now move on to the next todo above the line (`nextTodo`),
 * rewriting the address rather than adding to the history, so Close still
 * returns to where the person came from. Not now writes nothing; it only adds
 * the todo to those passed over until focus closes. With no next, focus closes
 * to the list, leaving how many were done for it to say. A todo closed from
 * somewhere else is held on screen too, with who closed it and a Next.
 */
export function FocusScreen({ list, todoRef }: { list: string; todoRef?: string }) {
  const state = useShownList(list);
  const now = useNow();
  const [owner, setOwner] = useState<{ name: string | undefined } | null>(null);
  const [note, setNote] = useState('');
  const [held, setHeld] = useState<string | null>(null);
  const [waitOpen, setWaitOpen] = useState(false);
  // Passed over with Not now, and done here: kept for as long as focus is open, and nowhere else.
  const [passed, setPassed] = useState<ReadonlySet<string>>(() => new Set());
  const [doneInFocus, setDoneInFocus] = useState(0);
  // The keys above the line as last seen while the todo on screen was open: a closed todo has no rank in the copy.
  const order = useRef<string[]>([]);
  // The look the person chose, kept on this phone: not per list, and never sent anywhere.
  const [look, setLook] = useState<Look>(readLook);
  useKeyboardInset();
  const full = state.kind === 'found' ? state.list.full : null;
  const closing = useClosing(full);
  // Held here, not in the menu: the split sheet outlasts the action that opens it. Splitting moves nothing on this screen.
  const [splitting, setSplitting] = useState(false);
  // The sheet Draft it opens: held here, as the split sheet is, since asking is not part of the one list of actions.
  const [asking, setAsking] = useState(false);
  const askOpener = useRef<HTMLElement | null>(null);
  useFocusBack(asking, askOpener);
  const noSignal = useStanding().kind === 'no-signal';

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
    >
      <ClockSwitch />
    </FocusMenu>
  );

  const shape = useMemo(() => (full ? shapeList(full, now, owner?.name) : null), [full, now, owner?.name]);

  let todo: ShownTodo | undefined;
  if (state.kind === 'found') {
    if (todoRef !== undefined) todo = resolveTodo(state.list, todoRef);
    else if (held !== null) todo = resolveTodo(state.list, held);
    else if (shape && owner) todo = topTodo(shape, owner.name);
  }

  useEffect(() => {
    if (shape && todo && todo.state === 'open') order.current = shape.before.map((one) => one.key);
    // Only the todo's key and state and the line matter; `todo` and `shape` are fresh objects.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [todo?.key, todo?.state, shape]);

  const next = todo && shape ? nextTodo({ order: order.current, before: shape.before, from: todo.key, ownerName: owner?.name, passed }) : undefined;
  const position = todo && shape ? focusPosition(shape, todo.key) : null;

  /** On to `to`, the address swapped for its own; with none, to the list, leaving how many were done. */
  function moveOn(to: ShownTodo | undefined, done: number) {
    setNote('');
    if (to) {
      replace(focusPath(list, to.key));
      return;
    }
    setOutcome({ list, done });
    replace(listPath(list));
  }

  const handOff = useHandOff({ full, todo, ownerName: owner?.name });
  const draftSent = useDraftSent(todo);
  const hatchIt = useHatchIt({ todo, list });
  const actions = useTodoActions({
    todo,
    list,
    closing,
    waitOnIt: () => setWaitOpen(true),
    onSplit: () => setSplitting(true),
    canHandOff: handOff.canHandOff,
    onHandOff: handOff.start,
    onHatchIt: hatchIt.start,
  });
  // On the bare address, the first thing done to the top todo holds it where it is.
  const heldActions = actions.map((action) => ({
    ...action,
    run: (opener?: HTMLElement | null) => {
      if (todoRef === undefined && todo) setHeld(todo.key);
      action.run(opener);
    },
  }));

  // The clock. Paused is this screen's own state, and counts only for the todo it was set on, so Next to another todo is never paused.
  // It also ends the moment a stretch runs on the todo again: Resume leaves it set until the stretch is read back, so the card never blinks out.
  const open = useStretch();
  // A stretch owed an answer blocks the next one opening, until the sheet (mounted in `App`) is answered.
  const owedList = useOwed();
  const owedBlocks = owedList === undefined || owedList.length > 0;
  // With the clock off, or not yet read, no stretch opens and no card is drawn.
  const clockOn = useClockOn();
  const [paused, setPaused] = useState<{ todo: string; banked: number } | null>(null);
  const shownList = state.kind === 'found' ? state.list : undefined;
  const mine = todo ? stretchOn(open, shownList, todo.key) : undefined;
  const pausedHere = todo !== undefined && paused?.todo === todo.key && !mine ? paused : null;
  // What the effect below reads when it runs: not what it depends on, since a Resume opens the stretch itself with what it banked.
  const latest = useRef({ paused: pausedHere !== null, list: shownList });
  latest.current = { paused: pausedHere !== null, list: shownList };
  const at = useSecond(todo?.state === 'open' && mine !== undefined);
  const clock: Clock | null =
    clockOn === true && todo && todo.state === 'open' && (mine || pausedHere)
      ? readClock({ stretch: mine, banked: mine ? mine.banked : (pausedHere?.banked ?? 0), counted: todo.countedSeconds ?? 0, at })
      : null;

  // Focus open on an open todo starts a stretch of time; on a todo that is not open it ends the one on it, at the time it closed. A todo
  // this phone does not hold, or the phone holding another person's lists, throws: no clock is drawn and the screen still works.
  // Nothing opens while a stretch is owed an answer; the effect runs again once it empties.
  useEffect(() => {
    if (!todo) return;
    if (todo.state === 'open') {
      if (!latest.current.paused && !owedBlocks && clockOn === true) void keep.openStretch(list, todo.key, 0).catch(() => {});
      return;
    }
    void (async () => {
      // Only a stretch on this todo: one left on another is ended when focus opens on an open todo.
      if (!stretchOn(await keep.stretch(), latest.current.list, todo.key)) return;
      await keep.endStretch({ closedAt: todo.closedAt });
    })().catch(() => {});
    // Only the key and state matter: `todo` is a fresh object, and the rest is read through `latest`.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [list, todo?.key, todo?.state, owedBlocks, clockOn]);

  // Turning the clock off leaves nothing paused, so turning it on starts afresh rather than waiting on a Resume.
  useEffect(() => {
    if (clockOn === false) setPaused(null);
  }, [clockOn]);

  /** Ends the stretch where focus is left or moved on from. Leaving the app does not: only the ways out do. */
  const endStretch = () => void keep.endStretch().catch(() => {});

  async function pause() {
    if (!todo) return;
    const key = todo.key;
    try {
      setPaused({ todo: key, banked: await keep.pauseStretch() });
    } catch {
      // Nothing was ended, so nothing is paused.
    }
  }

  function resume() {
    if (!todo || !pausedHere) return;
    const { banked } = pausedHere;
    void keep.openStretch(list, todo.key, banked).catch(() => {});
  }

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

  const offer = closing.offer ?? handOff.offer ?? draftSent.offer;

  return root(
    <>
      <FocusBody
        todo={todo}
        now={now}
        members={full?.members}
        ownerName={owner?.name}
        onDraftSent={draftSent.mark}
        actions={heldActions}
        note={note}
        onNoteChange={setNote}
        onLog={() => {
          const body = note.trim();
          if (!body) return;
          void keep.change({ kind: 'comment', todo: todo.key, body });
          void keep.touchStretch().catch(() => {});
          setNote('');
        }}
        onClose={() => {
          endStretch();
          goBack(todoRef !== undefined ? todoPath(list, todo.key) : listPath(list));
        }}
        position={position}
        next={next?.title ?? null}
        closedWhy={owner ? closedSentence(todo, owner.name) : null}
        onDone={() =>
          closing.tick(todo.key, () => {
            endStretch();
            setDoneInFocus((count) => count + 1);
            moveOn(next, doneInFocus + 1);
          })
        }
        onNotNow={() => {
          setPassed((set) => new Set(set).add(todo.key));
          endStretch();
          moveOn(next, doneInFocus);
        }}
        onNext={() => {
          endStretch();
          moveOn(next, doneInFocus);
        }}
        agent={handOff.canAsk ? handOff.agent : null}
        noSignal={noSignal}
        onAsk={(from) => {
          askOpener.current = from;
          setAsking(true);
        }}
        menu={menu}
        clock={clock}
        paused={pausedHere !== null}
        onPause={() => void pause()}
        onResume={resume}
      />
      {asking && (
        <AskAgentSheet
          noSignal={noSignal}
          onClose={() => setAsking(false)}
          onAsk={(note) =>
            handOffFrom({
              hold: () => handOff.ask(note),
              endStretch,
              moveOn,
              next,
              done: doneInFocus,
            })
          }
        />
      )}
      {waitOpen && (
        <WaitOnItSheet
          waitsOn={waitingOn(todo.tickets)}
          onClose={() => setWaitOpen(false)}
          onPick={(picked) => {
            setWaitOpen(false);
            void keep.change(waitChange(todo.key, picked));
          }}
        />
      )}
      {splitting && todo.state === 'open' && <SplitSheet todo={todo} list={list} onClose={() => setSplitting(false)} />}
      <UndoBar
        what={offer?.what}
        title={offer?.title ?? null}
        withFoot
        onUndo={() => {
          if (closing.offer) return closing.undo();
          if (!handOff.offer && draftSent.offer) return draftSent.undo();
          // Focus had already moved on: go back to the todo that was handed off.
          const key = handOff.undo();
          if (key) replace(focusPath(list, key));
        }}
      />
      {handOff.sheet && (
        <HandOffSheet
          {...handOff.sheet}
          // The todo is no longer the person's, so it goes the way Not now goes, stretch ended and all.
          onHandOff={(to, note) =>
            handOffFrom({
              hold: () => handOff.sheet?.onHandOff(to, note),
              endStretch,
              moveOn,
              next,
              done: doneInFocus,
            })
          }
        />
      )}
      {hatchIt.sheet && (
        // The change is in the queue and the strip lists it, so there is no Undo; the todo is out of the way, as after Hand off.
        <HatchItSheet {...hatchIt.sheet} onFiled={() => moveOn(next, doneInFocus)} />
      )}
    </>,
  );
}
