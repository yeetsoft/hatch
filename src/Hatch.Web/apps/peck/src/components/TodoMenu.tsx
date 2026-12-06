import { useEffect, useRef, useState } from 'react';
import type { ShownTodo } from '../keep';
import { todoPath } from '../lib/route';
import { useFocusBack } from '../lib/useFocusBack';
import { Sheet } from './Sheet';

/** How long the sheet says **Copied** before it goes back to saying Copy link. */
export const COPIED_MS = 2000;

/** Why Copy link is off for a todo made here and not yet sent: it has no key, so no address. */
export const NO_LINK_WORDS = 'Not sent yet, so it has no link';

/**
 * What the sheet holds: Drop for an open todo, Reopen for a done or a dropped
 * one, and Copy link, off with its reason beside it for a todo with no key yet.
 * Pure, so the choices can be read without opening the sheet.
 */
export function TodoMenuChoices({
  todo,
  copied,
  onDrop,
  onReopen,
  onCopy,
}: {
  todo: ShownTodo;
  copied: boolean;
  onDrop: () => void;
  onReopen: () => void;
  onCopy: () => void;
}) {
  const noLink = todo.madeHere === true;
  return (
    <>
      <div className="peck-sheet-actions peck-todo-menu">
        {todo.state === 'open' ? (
          <button type="button" className="peck-sheet-choice" onClick={onDrop}>
            Drop
          </button>
        ) : (
          <button type="button" className="peck-sheet-choice" onClick={onReopen}>
            Reopen
          </button>
        )}
        <button type="button" className="peck-sheet-choice" disabled={noLink} aria-describedby={noLink ? 'peck-todo-menu-why' : undefined} onClick={onCopy}>
          {copied ? 'Copied' : 'Copy link'}
        </button>
      </div>
      {noLink && (
        <p id="peck-todo-menu-why" className="peck-todo-menu-why">
          {NO_LINK_WORDS}
        </p>
      )}
      <p className="peck-sr-only" role="status">
        {copied ? 'Link copied' : ''}
      </p>
    </>
  );
}

/**
 * The page's menu: a button in the top bar, labelled More, that opens a sheet
 * of what can be done to this todo as a whole. Choosing Drop or Reopen shuts
 * the sheet and does it; Copy link stays to say **Copied**. Focus goes back to
 * the button when the sheet shuts, however it shuts.
 */
export function TodoMenu({ todo, list, onDrop, onReopen }: { todo: ShownTodo; list: string; onDrop: () => void; onReopen: () => void }) {
  const [open, setOpen] = useState(false);
  const [copied, setCopied] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  useFocusBack(open, button);

  // **Copied** lasts a moment.
  useEffect(() => {
    if (!copied) return;
    const timer = setTimeout(() => setCopied(false), COPIED_MS);
    return () => clearTimeout(timer);
  }, [copied]);

  const shut = () => {
    setOpen(false);
    setCopied(false);
  };

  async function copy() {
    try {
      await navigator.clipboard.writeText(location.origin + todoPath(list, todo.key));
      setCopied(true);
    } catch {
      // The browser would not let the page write to the clipboard: nothing was copied, and the sheet says nothing it did not do.
    }
  }

  return (
    <>
      <button ref={button} type="button" className="peck-todo-more" aria-label="More" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(true)}>
        <svg width="20" height="20" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
          <circle cx="4" cy="10" r="1.75" fill="currentColor" />
          <circle cx="10" cy="10" r="1.75" fill="currentColor" />
          <circle cx="16" cy="10" r="1.75" fill="currentColor" />
        </svg>
      </button>
      {open && (
        <Sheet title="This todo" onClose={shut}>
          <TodoMenuChoices
            todo={todo}
            copied={copied}
            onDrop={() => {
              shut();
              onDrop();
            }}
            onReopen={() => {
              shut();
              onReopen();
            }}
            onCopy={() => void copy()}
          />
        </Sheet>
      )}
    </>
  );
}
