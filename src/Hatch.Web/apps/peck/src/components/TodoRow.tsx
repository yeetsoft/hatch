import { useSortable } from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { PECK_MARK_EGG, PECK_MARK_VIEWBOX } from '@hatch/ui/peckMark';
import type { MouseEvent, ReactNode } from 'react';
import type { ShownTodo } from '../keep';
import { ageWords } from '../lib/ageWords';
import { formatTime } from '../lib/formatTime';
import { isPlainClick } from '../lib/plainClick';
import { todoPath } from '../lib/route';
import { ticketsOf } from '../lib/ticketLinks';
import { closedBy } from '../lib/tick';
import { go, rememberScroll } from '../lib/useRoute';
import { Avatar } from './Avatar';
import { PeckMark } from './PeckMark';
import { SourceMark } from './SourceMark';
import { TicketChip } from './TicketChips';

/** The egg with nothing ticked on it yet: the row's own bullet, inside the checkbox. */
function EmptyEgg() {
  return (
    <svg className="peck-row-egg" viewBox={PECK_MARK_VIEWBOX} width={12} height={14.4} aria-hidden="true" focusable="false">
      <path d={PECK_MARK_EGG} fill="none" stroke="currentColor" strokeWidth={1.6} />
    </svg>
  );
}

/**
 * A todo's egg as a checkbox: empty to tick it off, the filled egg of Peck's
 * own mark where it is done. The button is the tap area, never smaller than
 * 44px square; the egg sits in its middle. Done is said by the checkbox and by
 * the struck-through title beside it, never by colour alone.
 */
function Tick({ title, done, onToggle }: { title: string; done: boolean; onToggle?: () => void }) {
  return (
    <button type="button" role="checkbox" aria-checked={done} aria-label={`Done: ${title}`} className="peck-tick" onClick={onToggle}>
      {done ? <PeckMark className="peck-row-egg peck-row-egg--done" size={14.4} /> : <EmptyEgg />}
    </button>
  );
}

/** Never the Slack mark's hash: a speech bubble, so the two are told apart. Decoration beside the count it sits next to. */
function CommentsMark() {
  return (
    <svg className="peck-row-comments-mark" viewBox="0 0 16 16" width={14} height={14} aria-hidden="true" focusable="false">
      <path d="M2 3.5h12v7.5H6.5L3 14.5V11H2z" fill="none" stroke="currentColor" strokeWidth={1.3} strokeLinejoin="round" />
    </svg>
  );
}

/** The body of a row: a link to the todo's page, which a plain click opens without a page load and a modified one leaves to the browser. */
function RowLink({ href, children }: { href: string; children: ReactNode }) {
  return (
    <a
      className="peck-row-body peck-row-link"
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        rememberScroll(window.scrollY);
        go(href);
      }}
    >
      {children}
    </a>
  );
}

/**
 * One placed todo in the list, in the order `components/ListScreen.tsx` reads
 * them: the egg to tick it off, the title, who asked, where it came from, how
 * old it is, how many comments it has, and whose it is when it is not the
 * owner's, and last the first ticket it is tied to, with `+N` for the rest
 * (`asOf` and `noSignal` say when it was last heard, as the chip does).
 * `onTick` is asked for with the todo's key. The rest of the row is a
 * link to the todo's own page (HA-3028); a modified click is left to the
 * browser, so the row can still be opened in a new tab or copied.
 *
 * The row is the handle: a press-and-hold, or a mouse moved a few pixels, lifts
 * it, and Space does from the keyboard. It moves up and down only, so `x` is
 * zeroed. The `role` dnd-kit offers is left off, since a list item is one.
 */
export function TodoRow({
  todo,
  now,
  ownerName,
  listKey,
  asOf = 0,
  noSignal = false,
  onTick,
}: {
  todo: ShownTodo;
  now: Date;
  ownerName?: string;
  listKey: string;
  /** When Hatch last answered for the list (ms since the epoch); read only with no signal. */
  asOf?: number;
  noSignal?: boolean;
  onTick?: (key: string) => void;
}) {
  const asker = todo.askedBy?.name;
  const holder = todo.assignee?.name;
  const hasIt = holder && holder !== ownerName;
  const href = todoPath(listKey, todo.key);

  const { attributes, listeners, setNodeRef, transform, transition, isDragging } = useSortable({ id: todo.key });

  return (
    <li
      ref={setNodeRef}
      {...attributes}
      {...listeners}
      role={undefined}
      data-todo={todo.key}
      className={isDragging ? 'peck-row peck-row--lifted' : 'peck-row'}
      style={{ transform: CSS.Translate.toString(transform && { ...transform, x: 0 }), transition }}
    >
      <Tick title={todo.title} done={false} onToggle={onTick && (() => onTick(todo.key))} />
      <RowLink href={href}>
        <p className="peck-row-title">{todo.title}</p>
        <div className="peck-row-meta">
          {asker && (
            <span className="peck-row-asker">
              <Avatar name={asker} showName small />
            </span>
          )}
          {todo.source && <SourceMark kind={todo.source.kind} className="peck-row-source" />}
          <span className="peck-row-age peck-count">{ageWords(todo.createdAt, now)}</span>
          {todo.comments.length > 0 && (
            <span className="peck-row-comments">
              <CommentsMark />
              {todo.comments.length}
            </span>
          )}
          <TicketChip tickets={ticketsOf(todo)} asOf={asOf} noSignal={noSignal} />
        </div>
        {hasIt && <p className="peck-row-has-it">{holder} has it</p>}
      </RowLink>
    </li>
  );
}

/**
 * One todo done today: the filled egg, which takes the tick back, the title
 * struck through, who asked, the time it was done, and who ticked it where it
 * was somebody other than the owner. `onReopen` is asked for with the key. The
 * rest of the row is a link to the todo's page, as a `TodoRow`'s is.
 */
export function DoneRow({
  todo,
  ownerName,
  listKey,
  onReopen,
}: {
  todo: ShownTodo;
  ownerName?: string;
  listKey: string;
  onReopen?: (key: string) => void;
}) {
  const asker = todo.askedBy?.name;
  const ticker = closedBy(todo, ownerName);
  const at = todo.closedAt === null ? null : Date.parse(todo.closedAt);

  return (
    <li className="peck-row peck-row--done">
      <Tick title={todo.title} done onToggle={onReopen && (() => onReopen(todo.key))} />
      <RowLink href={todoPath(listKey, todo.key)}>
        <p className="peck-row-title peck-row-title--done">{todo.title}</p>
        <div className="peck-row-meta">
          {asker && (
            <span className="peck-row-asker">
              <Avatar name={asker} showName small />
            </span>
          )}
          {at !== null && !Number.isNaN(at) && <span className="peck-row-age peck-count">{formatTime(at)}</span>}
        </div>
        {ticker && <p className="peck-row-has-it">{ticker} ticked it</p>}
      </RowLink>
    </li>
  );
}

/**
 * One todo waiting on Hatch: a `DoneRow` with no egg to tick, since it cannot
 * be done until its ticket lands. The title, who asked, and the ticket chip, in
 * a link to the todo's page.
 */
export function WaitingRow({
  todo,
  listKey,
  asOf = 0,
  noSignal = false,
}: {
  todo: ShownTodo;
  listKey: string;
  asOf?: number;
  noSignal?: boolean;
}) {
  const asker = todo.askedBy?.name;

  return (
    <li className="peck-row peck-row--waiting" data-waiting={todo.key}>
      <RowLink href={todoPath(listKey, todo.key)}>
        <p className="peck-row-title">{todo.title}</p>
        <div className="peck-row-meta">
          {asker && (
            <span className="peck-row-asker">
              <Avatar name={asker} showName small />
            </span>
          )}
          <TicketChip tickets={ticketsOf(todo)} asOf={asOf} noSignal={noSignal} />
        </div>
      </RowLink>
    </li>
  );
}
