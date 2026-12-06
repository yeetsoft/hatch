import {
  DndContext,
  KeyboardSensor,
  MouseSensor,
  TouchSensor,
  useSensor,
  useSensors,
  type DragEndEvent,
  type DragStartEvent,
} from '@dnd-kit/core';
import { SortableContext, sortableKeyboardCoordinates, useSortable, verticalListSortingStrategy } from '@dnd-kit/sortable';
import { CSS } from '@dnd-kit/utilities';
// Subpaths, never the `@hatch/ui` barrel: that one brings the board's component styles with it.
import { TOUCH_LIFT_DELAY_MS, TOUCH_LIFT_TOLERANCE_PX, useLiftGuard } from '@hatch/ui/liftGuard';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { keep } from '../keep';
import { shapeList, type ListShape } from '../lib/listShape';
import { announcementsFor, movedTo } from '../lib/rankAnnouncements';
import { LINE_ID, rankDrop } from '../lib/rankDrop';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { PeckMark } from './PeckMark';
import { StatusStrip } from './StatusStrip';
import { TodoRow } from './TodoRow';

/** A key that is no list on this phone, or one the person is not in. */
export const noticeFor = (key: string): string => `${key} isn’t a list on this phone, or you’re not on it.`;

/** One section of the list: its label and count, and its rows, or a few words where it has none. */
function Section({ label, rows, now, ownerName, empty }: { label: string; rows: ListShape['before']; now: Date; ownerName?: string; empty: string }) {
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
            <TodoRow key={todo.key} todo={todo} now={now} ownerName={ownerName} />
          ))}
        </ul>
      )}
    </section>
  );
}

/**
 * Today's line, one more item in the order a drag works on, so a row can be
 * dropped on either side of it. It does not lift yet (HA-3026 flips that).
 */
function TodayLine() {
  const { setNodeRef, transform, transition } = useSortable({ id: LINE_ID, disabled: { draggable: true } });
  return (
    <p ref={setNodeRef} className="peck-today-line" style={{ transform: CSS.Translate.toString(transform && { ...transform, x: 0 }), transition }}>
      Today’s line
    </p>
  );
}

/**
 * The sections and the line between them as one list a row can be dragged
 * through. `order`, where given, is the order to draw instead of the shape's
 * own: a drop shows at once, before what was written has been read back.
 * `onHold` says when a row is lifted and when it is let go with nothing to
 * write; `onDrop` says what was dropped where, and the screen lets go after.
 */
function Ranked({ shape, now, ownerName, order, onHold, onDrop }: ListBodyProps) {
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
    const moved = String(event.active.id);
    const after = movedTo(natural, moved, event.over ? String(event.over.id) : undefined);
    if (after.every((id, index) => id === natural[index])) {
      onHold?.(false);
      return;
    }
    if (event.activatorEvent instanceof KeyboardEvent) refocus.current = moved;
    onDrop?.({ moved, before: natural, after });
  };

  const putBack = () => {
    setActiveId(null);
    onHold?.(false);
  };

  return (
    <DndContext sensors={order ? [] : sensors} accessibility={{ announcements }} onDragStart={lift} onDragEnd={letGo} onDragCancel={putBack}>
      <SortableContext items={shown} strategy={verticalListSortingStrategy}>
        <Section label="Before the line" rows={before} now={now} ownerName={ownerName} empty="Nothing is before the line yet." />
        <TodayLine />
        <Section label="Next" rows={next} now={now} ownerName={ownerName} empty="Nothing is next." />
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
  order?: string[];
  onHold?: (held: boolean) => void;
  onDrop?: (drop: Drop) => void;
};

/**
 * The two sections and the line between them, or the one sentence that
 * stands in for both where the list has no placed, open todo. `shape` is
 * `listShape.ts`'s own split, already made for the masthead's counts.
 */
export function ListBody(props: ListBodyProps) {
  const { shape } = props;
  if (shape.toGo === 0 && shape.next.length === 0) return <p className="peck-list-clear">The list is clear.</p>;
  return <Ranked {...props} />;
}

/**
 * `/peck/lists/{key}`: the egg mark, the list's name, "Today", how today
 * stands, and every placed open todo in rank order, split at the person's own
 * line. Drawn the same with no signal, from whatever `keep` has kept; the
 * strip from `StatusStrip` sits under the masthead whichever it is.
 */
export function ListScreen({ listKey }: { listKey: string }) {
  /* A row is lifted, or has just been dropped and is being kept: the list shown stays as it was. */
  const [held, setHeld] = useState(false);
  const state = useShownList(listKey, held);
  const now = useNow();
  /* The order a drop made, drawn at once from the list it was made on, until the read that has it in arrives. */
  const [dropped, setDropped] = useState<{ from: typeof state; order: string[] } | null>(null);
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);

  useEffect(() => {
    let live = true;
    void keep.owner().then((owner) => {
      if (live) setOwnerName(owner?.name);
    });
    return () => {
      live = false;
    };
  }, []);

  const shape = useMemo(() => (state.kind === 'found' ? shapeList(state.list.full, now) : null), [state, now]);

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

  return (
    <>
      <header className="peck-masthead peck-list-masthead">
        <PeckMark className="peck-mark" size={28} />
        <div className="peck-list-masthead-text">
          <p className="peck-list-masthead-name">{state.kind === 'found' ? state.list.full.name : ''}</p>
          <h1>Today</h1>
          {shape && <p className="peck-list-count peck-count">{`${shape.toGo} to go · ${shape.doneToday} done today`}</p>}
        </div>
      </header>
      <StatusStrip />
      <main className="peck-page peck-list-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {noticeFor(listKey)}
          </p>
        )}
        {shape && <ListBody shape={shape} now={now} ownerName={ownerName} order={dropped?.from === state ? dropped.order : undefined} onHold={setHeld} onDrop={drop} />}
      </main>
    </>
  );
}
