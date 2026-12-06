import { useEffect, useRef, useState, type MouseEvent } from 'react';
import { keep } from '../keep';
import { shapeList, type ListShape } from '../lib/listShape';
import { isPlainClick } from '../lib/plainClick';
import { todoPath } from '../lib/route';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { go, rememberScroll, scrollToRestore } from '../lib/useRoute';
import { PeckMark } from './PeckMark';
import { StatusStrip } from './StatusStrip';
import { TodoRow } from './TodoRow';

/** A key that is no list on this phone, or one the person is not in. */
export const noticeFor = (key: string): string => `${key} isn’t a list on this phone, or you’re not on it.`;

function Section({
  label,
  rows,
  now,
  ownerName,
  empty,
  listKey,
}: {
  label: string;
  rows: ListShape['before'];
  now: Date;
  ownerName?: string;
  empty: string;
  listKey: string;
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
            <TodoRow key={todo.key} todo={todo} now={now} ownerName={ownerName} listKey={listKey} />
          ))}
        </ul>
      )}
    </section>
  );
}

/**
 * The two sections and the line between them, or the one sentence that
 * stands in for both where the list has no placed, open todo. `shape` is
 * `listShape.ts`'s own split, already made for the masthead's counts.
 */
export function ListBody({ shape, now, ownerName, listKey }: { shape: ListShape; now: Date; ownerName?: string; listKey: string }) {
  if (shape.toGo === 0 && shape.next.length === 0) return <p className="peck-list-clear">The list is clear.</p>;

  return (
    <>
      <Section label="Before the line" rows={shape.before} now={now} ownerName={ownerName} empty="Nothing is before the line yet." listKey={listKey} />
      <p className="peck-today-line">Today’s line</p>
      <Section label="Next" rows={shape.next} now={now} ownerName={ownerName} empty="Nothing is next." listKey={listKey} />
    </>
  );
}

/**
 * Opens the top todo above the person's line - what Focus does until HA-2997
 * gives it a page of its own. Disabled, and saying why to a screen reader,
 * where nothing stands above the line.
 */
export function FocusButton({ shape, listKey }: { shape: ListShape; listKey: string }) {
  const top = shape.before[0];

  if (!top) {
    return (
      <button type="button" className="peck-focus-button" disabled>
        Focus
        <span className="peck-sr-only"> — nothing is above the line.</span>
      </button>
    );
  }

  const href = todoPath(listKey, top.key);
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

/**
 * `/peck/lists/{key}`: the egg mark, the list's name, "Today", how today
 * stands, and every placed open todo in rank order, split at the person's own
 * line. Drawn the same with no signal, from whatever `keep` has kept; the
 * strip from `StatusStrip` sits under the masthead whichever it is.
 */
export function ListScreen({ listKey }: { listKey: string }) {
  const state = useShownList(listKey);
  const now = useNow();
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

  const shape = state.kind === 'found' ? shapeList(state.list.full, now) : null;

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
        <div className="peck-list-masthead-text">
          <p className="peck-list-masthead-name">{state.kind === 'found' ? state.list.full.name : ''}</p>
          <h1>Today</h1>
          {shape && <p className="peck-list-count peck-count">{`${shape.toGo} to go · ${shape.doneToday} done today`}</p>}
        </div>
        {shape && <FocusButton shape={shape} listKey={listKey} />}
      </header>
      <StatusStrip />
      <main className="peck-page peck-list-page">
        {state.kind === 'none' && (
          <p role="alert" className="peck-list-notice">
            {noticeFor(listKey)}
          </p>
        )}
        {shape && <ListBody shape={shape} now={now} ownerName={ownerName} listKey={listKey} />}
      </main>
    </>
  );
}
