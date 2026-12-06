import { useEffect, useState } from 'react';
import type { ShownTodo } from '../keep';
import { todoPath } from './route';
import type { Closing } from './useClosing';

/** How long Copy link says **Copied** before it goes back to saying Copy link. */
export const COPIED_MS = 2000;

/** Why Copy link is off for a todo made here and not yet sent: it has no key, so no address. */
export const NO_LINK_WORDS = 'Not sent yet, so it has no link';

/**
 * One thing that can be done to a todo as a whole. The todo's menu draws the
 * list as a sheet and Focus as a row, so a way out added here shows in both.
 */
export type TodoAction = {
  id: string;
  label: string;
  run: () => void;
  /** Present when the action is off for this todo: the reason, shown beside it. */
  disabledWhy?: string;
  /** The sheet stays open after it runs: the action says something back, as Copy link does. */
  keepsOpen?: boolean;
  /** Said aloud to a screen reader while it holds, where the label alone does not say enough. */
  announce?: string;
};

/**
 * The list for one todo, in the order it is shown: Drop for an open todo, Reopen
 * for a done or a dropped one, Split for an open one only, then Copy link, off with
 * its reason for a todo with no key yet. Pure, so what is offered can be read
 * without drawing either screen.
 */
export function todoActions({
  todo,
  copied,
  drop,
  reopen,
  split,
  copy,
}: {
  todo: ShownTodo;
  copied: boolean;
  drop: () => void;
  reopen: () => void;
  split: () => void;
  copy: () => void;
}): TodoAction[] {
  return [
    todo.state === 'open' ? { id: 'drop', label: 'Drop', run: drop } : { id: 'reopen', label: 'Reopen', run: reopen },
    ...(todo.state === 'open' ? [{ id: 'split', label: 'Split', run: split }] : []),
    {
      id: 'copy-link',
      label: copied ? 'Copied' : 'Copy link',
      run: copy,
      keepsOpen: true,
      announce: copied ? 'Link copied' : undefined,
      disabledWhy: todo.madeHere === true ? NO_LINK_WORDS : undefined,
    },
  ];
}

/**
 * What can be done to `todo`, as `todoActions` reads it, with Drop and Reopen
 * made through `closing`, Split asking its host to draw the split sheet (`onSplit`:
 * the menu's own sheet shuts when an action runs, so the host holds the split sheet),
 * and Copy link holding its own **Copied** for a moment. The one place a later way
 * out is added. Empty while there is no todo yet.
 */
export function useTodoActions({
  todo,
  list,
  closing,
  onSplit,
}: {
  todo: ShownTodo | undefined;
  list: string;
  closing: Pick<Closing, 'drop' | 'reopen'>;
  onSplit: () => void;
}): TodoAction[] {
  const [copied, setCopied] = useState(false);

  // **Copied** lasts a moment.
  useEffect(() => {
    if (!copied) return;
    const timer = setTimeout(() => setCopied(false), COPIED_MS);
    return () => clearTimeout(timer);
  }, [copied]);

  async function copy() {
    if (!todo) return;
    try {
      await navigator.clipboard.writeText(location.origin + todoPath(list, todo.key));
      setCopied(true);
    } catch {
      // The browser would not let the page write to the clipboard: nothing was copied, and nothing says it was.
    }
  }

  if (!todo) return [];
  return todoActions({
    todo,
    copied,
    drop: () => closing.drop(todo.key),
    reopen: () => closing.reopen(todo.key),
    split: onSplit,
    copy: () => void copy(),
  });
}
