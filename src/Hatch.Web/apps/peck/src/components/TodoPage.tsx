import { useEffect, useState, type MouseEvent, type ReactNode } from 'react';
import { keep, type ShownTodo } from '../keep';
import type { ClashField, EditInput } from '../keep/changes';
import type { ListMember, TodoComment, TodoTicket } from '../keep/types';
import { askersOf } from '../lib/askers';
import { isDraft } from '../lib/drafts';
import { givenWords } from '../lib/givenWords';
import type { MyAgent } from '../lib/myAgent';
import { useDraftSent } from '../lib/useDraftSent';
import { useHandOff } from '../lib/useHandOff';
import { useHatchIt } from '../lib/useHatchIt';
import { isOverdue } from '../lib/overdue';
import { formatDate } from '../lib/formatDate';
import { formatTime } from '../lib/formatTime';
import { isPlainClick } from '../lib/plainClick';
import { focusPath, listPath, todoPath } from '../lib/route';
import { renderMarkdown } from '../lib/renderMarkdown';
import { isRepeat, timesAsked } from '../lib/repeatAsk';
import { resolveTodo } from '../lib/todoRef';
import { trailWords } from '../lib/trailWords';
import { go, goBack } from '../lib/useRoute';
import { useKeyboardInset } from '../lib/useKeyboardInset';
import { useNeedsYou } from '../lib/useNeedsYou';
import { useClosing } from '../lib/useClosing';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { landedCardWords, landedOf } from '../lib/landed';
import { ticketsOf } from '../lib/ticketLinks';
import { waitChange, waitingOn } from '../lib/ticketSearch';
import { timeOf } from '../lib/timeShares';
import { useStanding } from '../lib/useStanding';
import { useTodoActions, type TodoAction } from '../lib/useTodoActions';
import { AgentMark } from './AgentMark';
import { AskedByField } from './AskedByField';
import { Avatar } from './Avatar';
import { ClientReportField } from './ClientReportField';
import { HandOffSheet } from './HandOffSheet';
import { HatchItSheet } from './HatchItSheet';
import { DraftCard } from './DraftCard';
import { DueField } from './DueField';
import { EditableTitle } from './EditableTitle';
import { LandedMark } from './LandedMark';
import { NeedsTicketField } from './NeedsTicketField';
import { NeedsYou } from './NeedsYou';
import { SourceEditor } from './SourceEditor';
import { StatusStrip } from './StatusStrip';
import { HatchEntry } from './HatchEntry';
import { FilingCard, TicketCard } from './TicketChips';
import { TimeField } from './TimeField';
import { SplitSheet } from './SplitSheet';
import { Tick } from './Tick';
import { TodoMenu } from './TodoMenu';
import { WaitOnItSheet } from './WaitOnItSheet';
import { UndoBar } from './UndoBar';
import { WhoDoesItField } from './WhoDoesItField';

/** A ref that names no todo this phone holds, or a list the person is not in. */
export const todoNoticeFor = (ref: string): string => `${ref} isn’t a todo on this phone, or you’re not on its list.`;

/**
 * One field of the page: its name, a **Needs you** where somebody else changed
 * it too (a tap opens the clash screen for this field alone), and the control
 * that changes it where it stands.
 */
function FieldRow({
  label,
  field,
  needsYou,
  names,
  children,
}: {
  label: string;
  /** The field a clash over it would be about; none for one that cannot clash. */
  field?: ClashField;
  needsYou: ReadonlySet<ClashField>;
  names: readonly string[];
  children: ReactNode;
}) {
  return (
    <section className="peck-todo-field">
      <p className="peck-label">{label}</p>
      {field && <NeedsYou field={field} needsYou={needsYou} names={names} />}
      {children}
    </section>
  );
}

/**
 * Which it is, and when - a done todo's own `closedAt`; a dropped one's too where
 * it was dropped here, else its latest `status_changed` event, since Hatch's own
 * dropped todos keep none. Null while open.
 */
export function closedWords(todo: ShownTodo): string | null {
  if (todo.state === 'open') return null;
  if (todo.state === 'done') return todo.closedAt ? `Done ${formatDate(todo.closedAt)}` : 'Done';
  if (todo.closedHere && todo.closedAt) return `Dropped ${formatDate(todo.closedAt)}`;
  const latest = [...todo.events].reverse().find((event) => event.kind === 'status_changed');
  return latest ? `Dropped ${formatDate(latest.at)}` : 'Dropped';
}

/**
 * Opens Focus on this todo. A plain link, not one of the todo's actions: Focus's own
 * row is those, and never offers itself. Off for a todo that is not open, with the
 * reason said to a screen reader.
 */
function FocusLink({ list, todo }: { list: string; todo: ShownTodo }) {
  if (todo.state !== 'open') {
    return (
      <button type="button" className="peck-focus-button" disabled>
        Focus
        <span className="peck-sr-only"> — only an open todo can be focused on.</span>
      </button>
    );
  }

  const href = focusPath(list, todo.key);
  return (
    <a
      className="peck-focus-button"
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        go(href);
      }}
    >
      Focus
    </a>
  );
}

/** The comments, oldest first. An agent's draft is its card alone: the card says whose it is. */
function Talk({ todo, members, ownerName, onSent }: { todo: ShownTodo; members: readonly ListMember[]; ownerName?: string; onSent?: (comment: TodoComment) => void }) {
  return (
    <section className="peck-todo-talk">
      <p className="peck-label">Talk</p>
      {todo.comments.length === 0 ? (
        <p className="peck-todo-talk-empty">Nothing said yet.</p>
      ) : (
        <ul className="peck-todo-comments">
          {todo.comments.map((comment) =>
            isDraft(comment) ? (
              <li key={comment.id} className="peck-todo-comment peck-todo-comment--draft">
                <DraftCard todo={todo} comment={comment} members={members} ownerName={ownerName} onSent={onSent} />
              </li>
            ) : (
              <li key={comment.id} className="peck-todo-comment">
                <p className="peck-todo-comment-meta">
                  <Avatar name={comment.author} showName small />
                  {' · '}
                  <span className="peck-count">
                    {formatDate(comment.createdAt)} {formatTime(Date.parse(comment.createdAt))}
                  </span>
                </p>
                {isRepeat(comment) && <p className="peck-todo-comment-again">Asked again</p>}
                {/* `renderMarkdown` sanitizes: see `lib/renderMarkdown.ts`. */}
                <div className="peck-markdown" dangerouslySetInnerHTML={{ __html: renderMarkdown(comment.body) }} />
              </li>
            ),
          )}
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

/**
 * The bar at the foot: a box and Send, and, where the todo can be asked of the
 * person's own agent, a second button beside it. The box reads "Comment, or
 * ask your agent" where that button shows, and "Comment" otherwise - Send
 * only ever comments, and the agent button alone sends what is typed as the
 * note. The no-signal line, where it shows, wraps to a row of its own.
 */
function CommentBar({
  comment,
  agent = null,
  noSignal = false,
  onChange,
  onSend,
  onAsk,
}: {
  comment: string;
  agent?: MyAgent | null;
  noSignal?: boolean;
  onChange: (text: string) => void;
  onSend: () => void;
  onAsk: (note: string) => void;
}) {
  const canSend = comment.trim() !== '';
  const placeholder = agent ? 'Comment, or ask your agent' : 'Comment';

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
        placeholder={placeholder}
        aria-label={placeholder}
        rows={1}
      />
      <button type="submit" className="peck-comment-send" disabled={!canSend}>
        Send
      </button>
      {agent && (
        <button
          type="button"
          className="peck-comment-ask"
          aria-label="Ask your agent"
          title="Ask your agent"
          aria-describedby={noSignal ? 'peck-ask-why' : undefined}
          onClick={() => onAsk(comment)}
        >
          <AgentMark />
        </button>
      )}
      {agent && noSignal && (
        <p id="peck-ask-why" className="peck-comment-ask-why">
          No signal. Your agent is told when this phone has signal.
        </p>
      )}
    </form>
  );
}

export interface TodoBodyProps {
  todo: ShownTodo;
  /** The list's own key, for the address the menu copies. */
  list: string;
  listName: string;
  ownerName?: string;
  /** The list's people, for who does it. */
  members: readonly ListMember[];
  /** The names this list has heard from, most recent first, for who asked. */
  askers: readonly string[];
  /** What the todo goes by: its key, and for one made here the id of its make. A clash over it names either. */
  names: readonly string[];
  /** The fields with a clash waiting for the person. */
  needsYou: ReadonlySet<ClashField>;
  now: Date;
  /** What can be done to the todo as a whole: the menu's sheet and Focus's row are drawn from this one list. */
  actions: readonly TodoAction[];
  /** When Hatch last answered for the list (ms since the epoch); a ticket card says so with no signal. */
  asOf?: number;
  noSignal?: boolean;
  /** The person's own agent in this list; the comment bar's second button shows only where it is given. */
  agent?: MyAgent | null;
  comment: string;
  onCommentChange: (text: string) => void;
  onSend: () => void;
  /** Hands the todo to the agent, with what was typed as the note. */
  onAsk: (note?: string) => void;
  /** One change to the fields named, made as they are chosen. */
  onEdit: (fields: EditInput) => void;
  /** Gives the todo to a person by id, or to nobody. */
  onAssign: (personId: string | null) => void;
  /** Makes the todo wait on a ticket, by key, with its title and column as the card shows them. */
  onWait?: (ticket: TodoTicket) => void;
  /** Stops the todo waiting on a ticket, by key. */
  onStopWaiting?: (ticket: string) => void;
  /** The egg ticked on an open todo. */
  onTick: () => void;
  /** The egg unticked on a done todo, or Reopen, from the menu: done or dropped, it is open again. */
  onReopen: () => void;
  /** Says a draft on the todo was sent. Without it the draft cards have no such button. */
  onDraftSent?: (comment: TodoComment) => void;
  onBack: () => void;
}

/**
 * Everything known about one todo, and the bar to comment on it: the bar
 * (Back, the list's name and the todo's own key, and the menu), the egg and title, one row
 * each for who asked, where it came from, the due date and who has it, a card
 * for each ticket it is tied to where it names any, Talk, and the trail, shut
 * at first. Every field changes where it stands, one change to
 * one field at a time, with no Save button. Pure, given what `TodoPage` has
 * resolved - rendered the same with no signal, since all of it is already on
 * the phone.
 */
export function TodoBody({
  todo,
  list,
  listName,
  ownerName,
  members,
  askers,
  names,
  needsYou,
  now,
  actions,
  asOf = 0,
  noSignal = false,
  agent = null,
  comment,
  onCommentChange,
  onSend,
  onAsk,
  onEdit,
  onAssign,
  onWait,
  onStopWaiting,
  onTick,
  onReopen,
  onDraftSent,
  onBack,
}: TodoBodyProps) {
  const tickets = ticketsOf(todo);
  const closed = closedWords(todo);
  const overdue = isOverdue(todo.dueAt, todo.state, now);
  const row = { needsYou, names };
  const given = givenWords(todo, { members, ownerName });
  const dropped = todo.state === 'dropped';
  const landed = landedOf(todo);
  // The same action the menu draws, so the two share one reason for being off. An open todo only: a closed one has none.
  const hatchAnother = actions.find((action) => action.id === 'hatch-it');

  return (
    <>
      <header className="peck-masthead peck-todo-masthead">
        <button type="button" className="peck-todo-back" onClick={onBack}>
          ‹ Back
        </button>
        <HatchEntry size={20} />
        <div className="peck-todo-masthead-text">
          <p className="peck-list-masthead-name">{listName}</p>
          {!todo.madeHere && <p className="peck-count peck-todo-key">{todo.key}</p>}
        </div>
        <TodoMenu actions={actions} />
      </header>
      <StatusStrip />
      <main className={agent && noSignal ? 'peck-page peck-todo-page peck-todo-page--ask-wraps' : 'peck-page peck-todo-page'}>
        <div className="peck-todo-egg-row">
          {/* Dropped, the egg is off: Reopen, in the menu, is the one way back. */}
          <Tick
            large
            title={todo.title}
            done={todo.state === 'done'}
            disabled={dropped}
            label={dropped ? 'Dropped: use Reopen in the menu' : undefined}
            onToggle={todo.state === 'done' ? onReopen : onTick}
          />
          <NeedsYou field="state" needsYou={needsYou} names={names} />
          <FocusLink list={list} todo={todo} />
        </div>
        <div className="peck-todo-title">
          {landed && <LandedMark landed={landed} />}
          <EditableTitle title={todo.title} onSave={(to) => onEdit({ title: { to } })} />
          <NeedsYou field="title" needsYou={needsYou} names={names} />
        </div>
        {closed && (
          <p className="peck-todo-closed" role="status">
            {closed}
          </p>
        )}

        <FieldRow label="Asked by" field="askedBy" {...row}>
          <AskedByField askedBy={todo.askedBy} askers={askers} onSave={(to) => onEdit({ askedBy: { to } })} />
          <p className="peck-todo-added">Added {formatDate(todo.createdAt)}</p>
          {timesAsked(todo) >= 2 && <p className="peck-todo-added">Asked {timesAsked(todo)} times</p>}
        </FieldRow>
        <FieldRow label="Where it came from" field="source" {...row}>
          <SourceEditor source={todo.source} onSave={(to) => onEdit({ source: { to } })} />
        </FieldRow>
        <FieldRow label="Due" field="dueAt" {...row}>
          <DueField dueAt={todo.dueAt} overdue={overdue} onSave={(to) => onEdit({ dueAt: { to } })} />
        </FieldRow>
        <FieldRow label="Needs a ticket" {...row}>
          <NeedsTicketField needsTicket={todo.needsTicket === true} onSave={(to) => onEdit({ needsTicket: { to } })} />
        </FieldRow>
        <FieldRow label="Client's report" field="leftOutOfReport" {...row}>
          <ClientReportField leftOut={todo.leftOutOfReport === true} onSave={(to) => onEdit({ leftOutOfReport: { to } })} />
        </FieldRow>
        <FieldRow label="Who does it" field="assignee" {...row}>
          <WhoDoesItField assignee={todo.assignee} members={members} ownerName={ownerName} onSave={onAssign} />
          {given && <p className="peck-todo-given">{given.line}</p>}
        </FieldRow>
        {timeOf(todo).total > 0 && (
          <FieldRow label="Time" {...row}>
            <TimeField todo={todo} ownerName={ownerName} />
          </FieldRow>
        )}
        {(tickets.length > 0 || todo.filing !== undefined) && (
          <FieldRow label="In Hatch" {...row}>
            <ul className="peck-ticket-cards">
              {tickets.map((ticket, index) => (
                <TicketCard
                  key={ticket.key || `hidden-${index}`}
                  ticket={ticket}
                  asOf={asOf}
                  noSignal={noSignal}
                  todoOpen={todo.state === 'open'}
                  tell={landedCardWords(todo, ticket)}
                  onWait={() => onWait?.(ticket)}
                  onStopWaiting={() => onStopWaiting?.(ticket.key)}
                />
              ))}
              {todo.filing !== undefined && <FilingCard />}
            </ul>
            {hatchAnother && (
              <>
                <button
                  type="button"
                  className="peck-hatchit-another"
                  disabled={hatchAnother.disabledWhy !== undefined}
                  aria-describedby={hatchAnother.disabledWhy !== undefined ? 'peck-hatchit-another-why' : undefined}
                  onClick={(event) => hatchAnother.run(event.currentTarget)}
                >
                  Hatch another
                </button>
                {hatchAnother.disabledWhy !== undefined && (
                  <p id="peck-hatchit-another-why" className="peck-hatchit-another-why">
                    {hatchAnother.disabledWhy}
                  </p>
                )}
              </>
            )}
          </FieldRow>
        )}

        <Talk todo={todo} members={members} ownerName={ownerName} onSent={onDraftSent} />
        <Trail todo={todo} />
      </main>
      <CommentBar comment={comment} agent={agent} noSignal={noSignal} onChange={onCommentChange} onSend={onSend} onAsk={onAsk} />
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
  const noSignal = useStanding().kind === 'no-signal';
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  const [comment, setComment] = useState('');
  const [waitOpen, setWaitOpen] = useState(false);
  useKeyboardInset();
  // Always the key, never `todoRef`: a todo made here has its make's id for a key until Hatch answers, and a change on it is laid over the copy under that id.
  const full = state.kind === 'found' ? state.list.full : undefined;
  const closing = useClosing(full);
  // Held here, not in the menu: the menu's sheet shuts when an action runs, and the split sheet must outlast it.
  const [splitting, setSplitting] = useState(false);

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
  const handOff = useHandOff({ full, todo, ownerName });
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

  // A change made before the key arrived names the id of the make, so a clash over it may name either.
  const names = todo ? [...new Set([todo.key, todoRef])] : [];
  const needsYou = useNeedsYou(names);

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

  const offer = closing.offer ?? handOff.offer ?? draftSent.offer;

  return (
    <>
      <TodoBody
        todo={todo}
        list={list}
        listName={full?.name ?? ''}
        ownerName={ownerName}
        members={full?.members ?? []}
        askers={full ? askersOf(full) : []}
        names={names}
        needsYou={needsYou}
        now={now}
        actions={actions}
        asOf={state.kind === 'found' ? state.list.answeredAt : 0}
        noSignal={noSignal}
        agent={handOff.canAsk ? handOff.agent : null}
        comment={comment}
        onCommentChange={setComment}
        onSend={() => {
          const trimmed = comment.trim();
          if (!trimmed) return;
          void keep.change({ kind: 'comment', todo: todo.key, body: trimmed });
          setComment('');
        }}
        onAsk={(note) => {
          handOff.ask(note);
          setComment('');
        }}
        onEdit={(fields) => void keep.change({ kind: 'edit', todo: todo.key, fields })}
        onAssign={(personId) => void keep.change({ kind: 'assign', todo: todo.key, assignee: personId === null ? null : { kind: 'person', id: personId } })}
        onWait={(ticket) => void keep.change({ kind: 'wait', todo: todo.key, ticket: ticket.key, shown: { title: ticket.title, column: ticket.column } })}
        onStopWaiting={(ticket) => void keep.change({ kind: 'unwait', todo: todo.key, ticket })}
        onTick={() => closing.tick(todo.key)}
        onReopen={() => closing.reopen(todo.key)}
        onDraftSent={draftSent.mark}
        onBack={() => goBack(listPath(list))}
      />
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
      <UndoBar onPage what={offer?.what} title={offer?.title ?? null} onUndo={closing.offer ? closing.undo : handOff.offer ? handOff.undo : draftSent.undo} />
      {handOff.sheet && <HandOffSheet {...handOff.sheet} />}
      {hatchIt.sheet && <HatchItSheet {...hatchIt.sheet} />}
    </>
  );
}
