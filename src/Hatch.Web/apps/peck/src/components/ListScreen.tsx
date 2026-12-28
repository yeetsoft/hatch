import {
  DndContext,
  KeyboardSensor,
  MouseSensor,
  TouchSensor,
  useSensor,
  useSensors,
  type DragCancelEvent,
  type DragEndEvent,
  type DragStartEvent,
} from '@dnd-kit/core';
import { SortableContext, sortableKeyboardCoordinates, useSortable, verticalListSortingStrategy } from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
// Subpaths, never the `@hatch/ui` barrel: that one brings the board's component styles with it.
import { TOUCH_LIFT_DELAY_MS, TOUCH_LIFT_TOLERANCE_PX, useLiftGuard } from '@hatch/ui/liftGuard';
import { useCallback, useEffect, useMemo, useRef, useState, type MouseEvent } from 'react';
import { keep, type ShownList } from '../keep';
import type { ListMember } from '../keep/types';
import { clearOutcome, outcomeWords, peekOutcome } from '../lib/focusOutcome';
import { topTodo } from '../lib/focusTodo';
import { inboxCounts } from '../lib/inbox';
import { shapeList, type ListShape } from '../lib/listShape';
import { isPlainClick } from '../lib/plainClick';
import { announcementsFor, movedTo } from '../lib/rankAnnouncements';
import { LINE_ID, rankDrop } from '../lib/rankDrop';
import { focusPath, reportPath } from '../lib/route';
import { swallowTap } from '../lib/swallowTap';
import { useClosing } from '../lib/useClosing';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { useShownLists } from '../lib/useShownLists';
import { useStanding } from '../lib/useStanding';
import { go, rememberScroll, scrollToRestore } from '../lib/useRoute';
import { CaptureBar } from './CaptureBar';
import { ClockInButton } from './ClockInButton';
import { Fold } from './Fold';
import { HatchEntry } from './HatchEntry';
import { InboxBanner } from './InboxBanner';
import { ListPeople } from './ListPeople';
import { ListSwitcher } from './ListSwitcher';
import { MeetingEntry } from './MeetingEntry';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { StatusStrip } from './StatusStrip';
import { TimeLink } from './TimeLink';
import { AgentRow, DoneRow, TodoRow, WaitingRow } from './TodoRow';
import { UndoBar } from './UndoBar';

/** A key that is no list on this phone, or one the person is not in. */
export const noticeFor = (key: string): string => `${key} isn’t a list on this phone, or you’re not on it.`;

function Section({
  label,
  rows,
  now,
  ownerName,
  members,
  empty,
  listKey,
  asOf,
  noSignal,
  onTick,
}: {
  label: string;
  rows: ListShape['before'];
  now: Date;
  ownerName?: string;
  members?: readonly ListMember[];
  empty: string;
  listKey: string;
  asOf?: number;
  noSignal?: boolean;
  onTick?: (key: string) => void;
}) {
  return (
    <section className="peck-list-section">
      <div className="peck-label peck-list-section-head">
        <span>{label}</span>
        <span className="peck-count">{rows.length}</span>
      </div>
      {rows.length === 0 ? (
        <p className="peck-list-section-empty">{empty}</p>
      ) : (
        <ul className="peck-rows">
          {rows.map((todo) => (
            <TodoRow key={todo.key} todo={todo} now={now} ownerName={ownerName} members={members} listKey={listKey} asOf={asOf} noSignal={noSignal} onTick={onTick} />
          ))}
        </ul>
      )}
    </section>
  );
}

/**
 * Today's line, one more item in the order a drag works on, so a row can be
 * dropped on either side of it, and lifted the same way a row is. `above` is
 * how many todos stand above it, for the line's own aria-label.
 */
/** The banner above the list: the inbox's count, and the line for tickets that landed. */
function ListBanner({ found, ownerName }: { found: ShownList['full']; ownerName?: string }) {
  const { count, landed, shelved } = inboxCounts(found, ownerName);
  return <InboxBanner listKey={found.key} count={count} landed={landed} shelved={shelved} />;
}

function TodayLine({ above }: { above: number }) {
  const { attributes, listeners, setNodeRef, transform, transition, isDragging } = useSortable({ id: LINE_ID });
  return (
    <p
      ref={setNodeRef}
      {...attributes}
      {...listeners}
      data-todo={LINE_ID}
      aria-label={`Today’s line · drag it. ${above} ${above === 1 ? 'todo' : 'todos'} above it.`}
      className={isDragging ? 'peck-today-line peck-today-line--lifted' : 'peck-today-line'}
      style={{ transform: CSS.Translate.toString(transform && { ...transform, x: 0 }), transition }}
    >
      Today’s line · drag it
    </p>
  );
}

/**
 * The sections and the line between them as one list a row can be dragged
 * through. `order`, where given, is the order to draw instead of the shape's
 * own: a drop shows at once, before what was written has been read back.
 * `onHold` says when a row is lifted and when it is let go with nothing to
 * write; `onDrop` says what was dropped where, and the screen lets go after.
 * A tick on a row asks `onTick`, with the todo's key.
 */
function Ranked({ shape, now, ownerName, members, listKey, asOf, noSignal, order, onHold, onDrop, onTick }: ListBodyProps) {
  const natural = useMemo(() => [...shape.before.map((todo) => todo.key), LINE_ID, ...shape.next.map((todo) => todo.key)], [shape]);
  const shown = order ?? natural;
  const todos = useMemo(() => new Map([...shape.before, ...shape.next].map((todo) => [todo.key, todo])), [shape]);
  const [activeId, setActiveId] = useState<string | null>(null);
  const refocus = useRef<string | null>(null);

  useLiftGuard(activeId !== null);

  // A mouse lifts after a few pixels. A finger waits out a press-and-hold, so a swipe still scrolls.
  const sensors = useSensors(
    useSensor(MouseSensor, { activationConstraint: { distance: 5 } }),
    useSensor(TouchSensor, { activationConstraint: { delay: TOUCH_LIFT_DELAY_MS, tolerance: TOUCH_LIFT_TOLERANCE_PX } }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );

  const announcements = useMemo(() => announcementsFor(shown, (id) => todos.get(id)?.title ?? id), [shown, todos]);

  // A row dropped across the line is drawn in the other section, a new element, so it takes the keyboard's focus back.
  useEffect(() => {
    if (refocus.current === null) return;
    const row = Array.from(document.querySelectorAll<HTMLElement>('[data-todo]')).find((one) => one.dataset.todo === refocus.current);
    refocus.current = null;
    row?.focus();
  });

  const before = shown.slice(0, shown.indexOf(LINE_ID)).flatMap((id) => todos.get(id) ?? []);
  const next = shown.slice(shown.indexOf(LINE_ID) + 1).flatMap((id) => todos.get(id) ?? []);

  const lift = (event: DragStartEvent) => {
    setActiveId(String(event.active.id));
    onHold?.(true);
  };

  const letGo = (event: DragEndEvent) => {
    setActiveId(null);
    // A lift that ends where it began is a drop, not a tap: dnd-kit refuses the click for 50ms, and a finger inside its slop is tapped after that.
    if (!(event.activatorEvent instanceof KeyboardEvent)) swallowTap();
    const moved = String(event.active.id);
    const after = movedTo(natural, moved, event.over ? String(event.over.id) : undefined);
    if (after.every((id, index) => id === natural[index])) {
      onHold?.(false);
      return;
    }
    if (event.activatorEvent instanceof KeyboardEvent) refocus.current = moved;
    onDrop?.({ moved, before: natural, after });
  };

  const putBack = (event?: DragCancelEvent) => {
    setActiveId(null);
    if (!(event?.activatorEvent instanceof KeyboardEvent)) swallowTap();
    onHold?.(false);
  };

  return (
    <DndContext sensors={order ? [] : sensors} accessibility={{ announcements }} onDragStart={lift} onDragEnd={letGo} onDragCancel={putBack}>
      <SortableContext items={shown} strategy={verticalListSortingStrategy}>
        <Section
          label="Before the line"
          rows={before}
          now={now}
          ownerName={ownerName}
          members={members}
          listKey={listKey}
          asOf={asOf}
          noSignal={noSignal}
          empty="Nothing is before the line yet."
          onTick={onTick}
        />
        <TodayLine above={before.length} />
        <Section label="Next" rows={next} now={now} ownerName={ownerName} members={members} listKey={listKey} asOf={asOf} noSignal={noSignal} empty="Nothing is next." onTick={onTick} />
      </SortableContext>
    </DndContext>
  );
}

/** What a drop hands up: the row, the order it was lifted from and the order it was dropped in, the line among them. */
type Drop = { moved: string; before: string[]; after: string[] };

type ListBodyProps = {
  shape: ListShape;
  now: Date;
  ownerName?: string;
  /** The list's members, which say whose agent a key-held todo is. */
  members?: readonly ListMember[];
  /** The list's own key, which the fold keeps whether it is open under. */
  listKey: string;
  /** When Hatch last answered for the list (ms since the epoch), for a ticket chip with no signal. */
  asOf?: number;
  noSignal?: boolean;
  order?: string[];
  onHold?: (held: boolean) => void;
  onDrop?: (drop: Drop) => void;
  onTick?: (key: string) => void;
  onReopen?: (key: string) => void;
  /** "Take it back" on a row of the agent's fold, with the todo's key. */
  onTakeBack?: (key: string) => void;
};

/**
 * The two sections and the line between them, or the one sentence that
 * stands in for both where the list has no placed, open todo, and after them
 * the fold of what waits on Hatch and the fold of what was done today, where
 * there is something for each. `shape` is
 * `listShape.ts`'s own split, already made for the masthead's counts. A tick
 * on a row asks `onTick`, and one on a filled egg in the fold asks `onReopen`,
 * each with the todo's key.
 */
export function ListBody(props: ListBodyProps) {
  const { shape, listKey, now, ownerName, asOf, noSignal, onReopen, onTakeBack } = props;

  // Not drawn at all with nothing out. Said once above its rows: the agent runs when the person runs it.
  const withAgent = shape.agent.length > 0 && (
    <Fold key={`${listKey}-agent`} list={listKey} name="with-your-agent" label="With your agent" count={shape.agent.length}>
      <p className="peck-fold-note">Your agent drafts when you run it.</p>
      <ul className="peck-rows">
        {shape.agent.map((todo) => (
          <AgentRow key={todo.key} todo={todo} now={now} listKey={listKey} onTakeBack={onTakeBack} />
        ))}
      </ul>
    </Fold>
  );

  // Not drawn at all with nothing waiting. Kept as the person left it, shut at first.
  const waiting = shape.waiting.length > 0 && (
    <Fold key={listKey} list={listKey} name="waiting-on-hatch" label="Waiting on Hatch" count={shape.waiting.length}>
      <ul className="peck-rows">
        {shape.waiting.map((todo) => (
          <WaitingRow key={todo.key} todo={todo} listKey={listKey} asOf={asOf} noSignal={noSignal} />
        ))}
      </ul>
    </Fold>
  );

  // Not drawn at all with nothing done today.
  const doneToday = shape.done.length > 0 && (
    <Fold key={listKey} list={listKey} name="done-today" label="Done today" count={shape.done.length}>
      <ul className="peck-rows">
        {shape.done.map((todo) => (
          <DoneRow key={todo.key} todo={todo} ownerName={ownerName} listKey={listKey} onReopen={onReopen} />
        ))}
      </ul>
    </Fold>
  );

  if (shape.toGo === 0 && shape.next.length === 0) {
    return (
      <>
        <p className="peck-list-clear">The list is clear.</p>
        {withAgent}
        {waiting}
        {doneToday}
      </>
    );
  }

  return (
    <>
      <Ranked {...props} />
      {withAgent}
      {waiting}
      {doneToday}
    </>
  );
}

/**
 * Opens Focus on the list's top todo: the first above the person's line that is
 * theirs or nobody's. The link is the bare address, which finds that todo again
 * each time it is drawn. Disabled, and saying why to a screen reader, where
 * there is none.
 */
/** The one line Focus leaves behind on closing, at the top of the page where it has the full width: how many were done in it, and how many are left above the line. */
export function FocusLine({ done, left }: { done: number; left: number }) {
  return (
    <p className="peck-list-focus-line peck-count" role="status">
      {outcomeWords(done, left)}
    </p>
  );
}

export function FocusButton({ shape, listKey, ownerName }: { shape: ListShape; listKey: string; ownerName?: string }) {
  const top = topTodo(shape, ownerName);

  if (!top) {
    return (
      <button type="button" className="peck-focus-button" disabled>
        Focus
        <span className="peck-sr-only"> — nothing above the line is yours to do.</span>
      </button>
    );
  }

  const href = focusPath(listKey);
  return (
    <a
      className="peck-focus-button"
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        rememberScroll(window.scrollY);
        go(href);
      }}
    >
      Focus
    </a>
  );
}

/** The way to the list's report, under the masthead's counts. */
export function ReportLink({ listKey }: { listKey: string }) {
  const href = reportPath(listKey);
  return (
    <a
      className="peck-list-report"
      href={href}
      onClick={(event: MouseEvent<HTMLAnchorElement>) => {
        if (!isPlainClick(event)) return;
        event.preventDefault();
        rememberScroll(window.scrollY);
        go(href);
      }}
    >
      Report
    </a>
  );
}

/**
 * `/peck/lists/{key}`: the egg mark, the list’s name as the switcher between
 * lists, the list’s people, "Today", how today stands, and every placed open
 * todo in rank order, split at the person’s own line, with what was done today
 * folded under them. Ticking a todo’s egg marks it done and offers Undo for a
 * few seconds; a filled egg in the fold takes a tick back. Drawn the same with
 * no signal, from whatever `keep` has kept; the
 * strip from `StatusStrip` sits under the masthead whichever it is. Once the
 * list is on the phone, the capture bar is fixed to the foot, and adds a todo.
 */
export function ListScreen({ listKey }: { listKey: string }) {
  /* A row is lifted, or has just been dropped and is being kept: the list shown stays as it was. */
  const [held, setHeld] = useState(false);
  const state = useShownList(listKey, held);
  const all = useShownLists();
  const now = useNow();
  const noSignal = useStanding().kind === 'no-signal';
  const asOf = state.kind === 'found' ? state.list.answeredAt : 0;
  /* The order a drop made, drawn at once from the list it was made on, until the read that has it in arrives. */
  const [dropped, setDropped] = useState<{ from: typeof state; order: string[] } | null>(null);
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  // What Focus left on closing to this list, read once on arriving and then forgotten.
  const [focused] = useState(() => peekOutcome(listKey));
  useEffect(() => {
    clearOutcome();
  }, []);

  useEffect(() => {
    let live = true;
    void keep.owner().then((owner) => {
      if (live) setOwnerName(owner?.name);
    });
    return () => {
      live = false;
    };
  }, []);

  const found = state.kind === 'found' ? state.list.full : null;
  const foundKey = found ? found.key : null;
  const { tick, reopen, undo, offer } = useClosing(found);

  // The list opened last is the list `/peck/` opens next, whether it was reached by the switcher or a link.
  useEffect(() => {
    if (foundKey !== null) void keep.setLastList(foundKey).catch(() => undefined);
  }, [foundKey]);

  const shape = useMemo(() => (found ? shapeList(found, now, ownerName) : null), [found, now, ownerName]);

  // Takes the todo back as the person's own: the same write that sets who has a todo, so it stands where it stood.
  const takeBack = useCallback(
    (todo: string) => {
      const owner = found?.members.find((member) => member.name === ownerName);
      if (!owner) return;
      void keep.change({ kind: 'assign', todo, assignee: { kind: 'person', id: owner.personId } }).catch(() => undefined);
    },
    [found, ownerName],
  );

  const drop = useCallback(
    async ({ moved, before, after }: Drop) => {
      setDropped({ from: state, order: after });
      try {
        for (const change of rankDrop({ list: listKey, moved, before, after })) await keep.change(change);
      } catch {
        // Nothing of it was kept: the list goes back to what it was read as.
        setDropped(null);
      }
      setHeld(false);
    },
    [listKey, state],
  );

  // Once, the first time the rows this list made are there to scroll among - restores where a todo's page was opened from (HA-3028).
  const restored = useRef(false);
  useEffect(() => {
    if (restored.current || !shape) return;
    restored.current = true;
    const y = scrollToRestore();
    if (y !== undefined) window.scrollTo(0, y);
    // `restored` guards this to once; `shape` is read only to know the rows have drawn.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [state.kind]);

  return (
    <>
      <header className="peck-masthead peck-list-masthead">
        <PeckMark className="peck-mark" size={28} />
        <HatchEntry />
        <div className="peck-list-masthead-text">
          {state.kind === 'loading' ? (
            <p className="peck-list-masthead-name" />
          ) : (
            <ListSwitcher
              name={state.kind === 'found' ? state.list.full.name : 'Lists'}
              currentKey={listKey}
              lists={all.ready ? all.lists : []}
              now={now}
              ownerName={ownerName}
            />
          )}
          <h1>Today</h1>
          {shape && <p className="peck-list-count peck-count">{`${shape.toGo} to go · ${shape.doneToday} done today`}</p>}
          <div className="peck-list-links">
            {found && <ReportLink listKey={found.key} />}
            <TimeLink />
          </div>
          <ClockInButton className="peck-clock-in--masthead" />
        </div>
        {state.kind === 'found' && (
          <ListPeople
            listKey={state.list.full.key}
            members={state.list.full.members}
            ownerName={ownerName}
            isOwner={state.list.myRole === 'owner'}
            open={state.list.full.open}
          />
        )}
        {shape && <FocusButton shape={shape} listKey={listKey} ownerName={ownerName} />}
      </header>
      <StatusStrip />
      <main className="peck-page peck-list-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {noticeFor(listKey)}
          </p>
        )}
        {shape && focused && focused.list === listKey && <FocusLine done={focused.done} left={shape.toGo} />}
        {found && <MeetingEntry listKey={found.key} listName={found.name} />}
        {found && <ListBanner found={found} ownerName={ownerName} />}
        {shape && found && (
          <ListBody
            shape={shape}
            now={now}
            ownerName={ownerName}
            members={found.members}
            listKey={found.key}
            asOf={asOf}
            noSignal={noSignal}
            order={dropped?.from === state ? dropped.order : undefined}
            onHold={setHeld}
            onDrop={drop}
            onTick={tick}
            onReopen={reopen}
            onTakeBack={takeBack}
          />
        )}
      </main>
      <UndoBar withCaptureBar={found !== null} what={offer?.what} title={offer?.title ?? null} onUndo={undo} />
      {found && <CaptureBar listKey={found.key} />}
    </>
  );
}
