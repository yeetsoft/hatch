import { useEffect, useState } from 'react';
import { keep } from '../keep';
import { shapeList, type ListShape } from '../lib/listShape';
import { useNow } from '../lib/useNow';
import { useShownList } from '../lib/useShownList';
import { PeckMark } from './PeckMark';
import { StatusStrip } from './StatusStrip';
import { TodoRow } from './TodoRow';

/** A key that is no list on this phone, or one the person is not in. */
export const noticeFor = (key: string): string => `${key} isn’t a list on this phone, or you’re not on it.`;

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
 * The two sections and the line between them, or the one sentence that
 * stands in for both where the list has no placed, open todo. `shape` is
 * `listShape.ts`'s own split, already made for the masthead's counts.
 */
export function ListBody({ shape, now, ownerName }: { shape: ListShape; now: Date; ownerName?: string }) {
  if (shape.toGo === 0 && shape.next.length === 0) return <p className="peck-list-clear">The list is clear.</p>;

  return (
    <>
      <Section label="Before the line" rows={shape.before} now={now} ownerName={ownerName} empty="Nothing is before the line yet." />
      <p className="peck-today-line">Today’s line</p>
      <Section label="Next" rows={shape.next} now={now} ownerName={ownerName} empty="Nothing is next." />
    </>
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
        {shape && <ListBody shape={shape} now={now} ownerName={ownerName} />}
      </main>
    </>
  );
}
