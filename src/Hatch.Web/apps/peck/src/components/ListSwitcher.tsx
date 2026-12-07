import { useRef, useState } from 'react';
import type { ShownList } from '../keep';
import { shapeList } from '../lib/listShape';
import { byName } from '../lib/opening';
import { useFocusBack } from '../lib/useFocusBack';
import { NewListSheet } from './NewListSheet';
import { Sheet } from './Sheet';

/**
 * The name of the open list, as a button with a chevron, the sheet of every list the person is in, and at its
 * foot "New list", which takes the sheet's place with the form that makes one.
 */
export function ListSwitcher({
  name,
  currentKey,
  lists,
  now,
  ownerName,
}: {
  name: string;
  currentKey: string;
  lists: readonly ShownList[];
  now: Date;
  /** The reader, whose own agent's todos are not counted to go. */
  ownerName?: string;
}) {
  const [open, setOpen] = useState<'lists' | 'new' | null>(null);
  const button = useRef<HTMLButtonElement>(null);

  // As `AvatarButton` does: Escape hands the focus back by itself, a tap outside and Close do not.
  useFocusBack(open !== null, button);

  return (
    <>
      <button
        ref={button}
        type="button"
        className="peck-list-switcher"
        aria-expanded={open === 'lists'}
        aria-haspopup="dialog"
        onClick={() => setOpen('lists')}
      >
        <span className="peck-list-switcher-name">{name}</span>
        <svg className="peck-list-switcher-chevron" width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" focusable="false">
          <path d="M2 4.5 6 8.5 10 4.5" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>
      {open === 'lists' && (
        <Sheet title="Your lists" onClose={() => setOpen(null)}>
          <ul className="peck-switcher-lists">
            {byName(lists).map((list) => {
              const current = list.key === currentKey;
              return (
                <li key={list.key}>
                  <a className="peck-switcher-row" href={`/peck/lists/${encodeURIComponent(list.key)}`} aria-current={current ? 'page' : undefined}>
                    <span className="peck-switcher-row-name">{list.full.name}</span>
                    <span className="peck-switcher-row-count peck-count">{`${shapeList(list.full, now, ownerName).toGo} to go`}</span>
                    <span className="peck-switcher-row-tick" aria-hidden="true">
                      {current ? '✓' : ''}
                    </span>
                  </a>
                </li>
              );
            })}
          </ul>
          <div className="peck-sheet-actions">
            <button type="button" className="peck-sheet-choice" onClick={() => setOpen('new')}>
              New list
            </button>
          </div>
        </Sheet>
      )}
      {open === 'new' && <NewListSheet onClose={() => setOpen(null)} />}
    </>
  );
}
