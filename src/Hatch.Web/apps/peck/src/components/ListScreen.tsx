import { useEffect, useRef, useState } from 'react';
import { keep, type ChangeInput } from '../keep';
import { UNDO_MS } from '../keep/pickTimer';
import { shapeList, type ListShape } from '../lib/listShape';
import { reopenChanges, tickChanges } from '../lib/tick';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { useShownLists } from '../lib/useShownLists';
import { Fold } from './Fold';
import { ListPeople } from './ListPeople';
import { ListSwitcher } from './ListSwitcher';
import { PeckMark } from './PeckMark';
import { StatusStrip } from './StatusStrip';
import { DoneRow, TodoRow } from './TodoRow';
import { UndoBar } from './UndoBar';

/** A key that is no list on this phone, or one the person is not in. */
export const noticeFor = (key: string): string => `${key} isn’t a list on this phone, or you’re not on it.`;

function Section({
  label,
  rows,
  now,
  ownerName,
  empty,
  onTick,
}: {
  label: string;
  rows: ListShape['before'];
  now: Date;
  ownerName?: string;
  empty: string;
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
            <TodoRow key={todo.key} todo={todo} now={now} ownerName={ownerName} onTick={onTick} />
          ))}
        </ul>
      )}
    </section>
  );
}

/**
 * The two sections and the line between them, or the one sentence that
 * stands in for both where the list has no placed, open todo, and after them
 * the fold of what was done today, where something was. `shape` is
 * `listShape.ts`'s own split, already made for the masthead's counts. A tick
 * on a row asks `onTick`, and one on a filled egg in the fold asks `onReopen`,
 * each with the todo's key.
 */
export function ListBody({
  shape,
  now,
  ownerName,
  listKey,
  onTick,
  onReopen,
}: {
  shape: ListShape;
  now: Date;
  ownerName?: string;
  /** The list's own key, which the fold keeps whether it is open under. */
  listKey: string;
  onTick?: (key: string) => void;
  onReopen?: (key: string) => void;
}) {
  // Not drawn at all with nothing done today.
  const doneToday = shape.done.length > 0 && (
    <Fold key={listKey} list={listKey} name="done-today" label="Done today" count={shape.done.length}>
      <ul className="peck-rows">
        {shape.done.map((todo) => (
          <DoneRow key={todo.key} todo={todo} ownerName={ownerName} onReopen={onReopen} />
        ))}
      </ul>
    </Fold>
  );

  if (shape.toGo === 0 && shape.next.length === 0) {
    return (
      <>
        <p className="peck-list-clear">The list is clear.</p>
        {doneToday}
      </>
    );
  }

  return (
    <>
      <Section label="Before the line" rows={shape.before} now={now} ownerName={ownerName} empty="Nothing is before the line yet." onTick={onTick} />
      <p className="peck-today-line">Today’s line</p>
      <Section label="Next" rows={shape.next} now={now} ownerName={ownerName} empty="Nothing is next." onTick={onTick} />
      {doneToday}
    </>
  );
}

/** The offer of Undo that follows a tick: which todo, what it was called, and the changes that put it back. */
type Offer = { id: number; key: string; title: string; undo: ChangeInput[] };

/**
 * `/peck/lists/{key}`: the egg mark, the list’s name as the switcher between
 * lists, the list’s people, "Today", how today stands, and every placed open
 * todo in rank order, split at the person’s own line, with what was done today
 * folded under them. Ticking a todo’s egg marks it done and offers Undo for a
 * few seconds; a filled egg in the fold takes a tick back. Drawn the same with
 * no signal, from whatever `keep` has kept; the
 * strip from `StatusStrip` sits under the masthead whichever it is.
 */
export function ListScreen({ listKey }: { listKey: string }) {
  const state = useShownList(listKey);
  const all = useShownLists();
  const now = useNow();
  const [ownerName, setOwnerName] = useState<string | undefined>(undefined);
  const [offer, setOffer] = useState<Offer | null>(null);
  // Todos with a tick or a take-back being made, so a second tap meanwhile does not make it twice.
  const making = useRef(new Set<string>());
  const offers = useRef(0);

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

  // The list opened last is the list `/peck/` opens next, whether it was reached by the switcher or a link.
  useEffect(() => {
    if (foundKey !== null) void keep.setLastList(foundKey).catch(() => undefined);
  }, [foundKey]);

  // The offer lasts a few seconds, and the next tick starts them again.
  useEffect(() => {
    if (offer === null) return;
    const timer = setTimeout(() => setOffer((held) => (held?.id === offer.id ? null : held)), UNDO_MS);
    return () => clearTimeout(timer);
  }, [offer]);

  /** The changes, one after another: each is laid over the copy before the next is checked against it. */
  async function make(key: string, changes: ChangeInput[], then?: () => void) {
    making.current.add(key);
    try {
      for (const change of changes) await keep.change(change);
      then?.();
    } catch {
      // The phone refused, or could not save it: nothing changed, and the row stays as it was.
    } finally {
      making.current.delete(key);
    }
  }

  function tick(key: string) {
    if (!found || making.current.has(key)) return;
    const todo = found.open.find((one) => one.key === key);
    const ticked = todo && tickChanges(found, key);
    // Already closed in the copy: nothing to tick.
    if (!todo || !ticked) return;
    void make(key, [ticked.done], () => setOffer({ id: ++offers.current, key, title: todo.title, undo: ticked.undo }));
  }

  function undo() {
    if (offer === null || making.current.has(offer.key)) return;
    const { key, undo: changes } = offer;
    setOffer(null);
    void make(key, changes);
  }

  function reopen(key: string) {
    if (!found || making.current.has(key)) return;
    const changes = reopenChanges(found, key);
    if (changes) void make(key, changes);
  }

  const shape = found ? shapeList(found, now) : null;

  return (
    <>
      <header className="peck-masthead peck-list-masthead">
        <PeckMark className="peck-mark" size={28} />
        <div className="peck-list-masthead-text">
          {state.kind === 'loading' ? (
            <p className="peck-list-masthead-name" />
          ) : (
            <ListSwitcher
              name={state.kind === 'found' ? state.list.full.name : 'Lists'}
              currentKey={listKey}
              lists={all.ready ? all.lists : []}
              now={now}
            />
          )}
          <h1>Today</h1>
          {shape && <p className="peck-list-count peck-count">{`${shape.toGo} to go · ${shape.doneToday} done today`}</p>}
        </div>
        {state.kind === 'found' && (
          <ListPeople listKey={state.list.full.key} members={state.list.full.members} ownerName={ownerName} isOwner={state.list.myRole === 'owner'} />
        )}
      </header>
      <StatusStrip />
      <main className="peck-page peck-list-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {noticeFor(listKey)}
          </p>
        )}
        {shape && found && <ListBody shape={shape} now={now} ownerName={ownerName} listKey={found.key} onTick={tick} onReopen={reopen} />}
      </main>
      <UndoBar title={offer?.title ?? null} onUndo={undo} />
    </>
  );
}
