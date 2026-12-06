import { useEffect, useRef, useState } from 'react';
import type { ShownList } from '../keep';
import { shapeList } from '../lib/listShape';
import { byName } from '../lib/opening';
import { Sheet } from './Sheet';

/** The name of the open list, as a button with a chevron, and the sheet of every list the person is in. */
export function ListSwitcher({ name, currentKey, lists, now }: { name: string; currentKey: string; lists: readonly ShownList[]; now: Date }) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const wasOpen = useRef(false);

  // As `AvatarButton` does: Escape hands the focus back by itself, a tap outside and Close do not.
  useEffect(() => {
    if (wasOpen.current && !open) button.current?.focus();
    wasOpen.current = open;
  }, [open]);

  return (
    <>
      <button
        ref={button}
        type="button"
        className="peck-list-switcher"
        aria-expanded={open}
        aria-haspopup="dialog"
        onClick={() => setOpen(true)}
      >
        <span className="peck-list-switcher-name">{name}</span>
        <svg className="peck-list-switcher-chevron" width="12" height="12" viewBox="0 0 12 12" aria-hidden="true" focusable="false">
          <path d="M2 4.5 6 8.5 10 4.5" fill="none" stroke="currentColor" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      </button>
      {open && (
        <Sheet title="Your lists" onClose={() => setOpen(false)}>
          <ul className="peck-switcher-lists">
            {byName(lists).map((list) => {
              const current = list.key === currentKey;
              return (
                <li key={list.key}>
                  <a className="peck-switcher-row" href={`/peck/lists/${encodeURIComponent(list.key)}`} aria-current={current ? 'page' : undefined}>
                    <span className="peck-switcher-row-name">{list.full.name}</span>
                    <span className="peck-switcher-row-count peck-count">{`${shapeList(list.full, now).toGo} to go`}</span>
                    <span className="peck-switcher-row-tick" aria-hidden="true">
                      {current ? '✓' : ''}
                    </span>
                  </a>
                </li>
              );
            })}
          </ul>
        </Sheet>
      )}
    </>
  );
}
