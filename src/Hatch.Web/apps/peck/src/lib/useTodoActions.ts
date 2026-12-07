import { useEffect, useState } from 'react';
import type { ShownTodo } from '../keep';
import { todoPath } from './route';
import type { Closing } from './useClosing';

/** How long Copy link says **Copied** before it goes back to saying Copy link. */
export const COPIED_MS = 2000;

/** Why Copy link is off for a todo made here and not yet sent: it has no key, so no address. */
export const NO_LINK_WORDS = 'Not sent yet, so it has no link';

/** Why Hatch it is off while a ticket from the todo waits to file: one tap is never two tickets. */
export const FILING_WORDS = 'A ticket from this todo is waiting to file';

/**
 * One thing that can be done to a todo as a whole. The todo's menu draws the
 * list as a sheet and Focus as a row, so a way out added here shows in both.
 */
export type TodoAction = {
  id: string;
  label: string;
  /** `opener` is the control that was pressed, for an action that opens a sheet and gives the focus back to it when it shuts. */
  run: (opener?: HTMLElement | null) => void;
  /** Present when the action is off for this todo: the reason, shown beside it. */
  disabledWhy?: string;
  /** The sheet stays open after it runs: the action says something back, as Copy link does. */
  keepsOpen?: boolean;
  /** Said aloud to a screen reader while it holds, where the label alone does not say enough. */
  announce?: string;
};

/**
 * The list for one todo, in the order it is shown: Drop for an open todo, Reopen
 * for a done or a dropped one, Wait on it for an open one, Split for an open one
 * too, then Copy link, off with its reason for a todo with no key yet, then Hand
 * off, for an open todo in a list with somebody else in it and left out otherwise.
 * Hatch it is for an open todo only: first where the todo needs a ticket,
 * otherwise right after Drop, and off with its reason while a ticket from the todo
 * waits to file. Pure, so what is offered can be read without drawing either screen.
 */
export function todoActions({
  todo,
  copied,
  drop,
  reopen,
  waitOnIt,
  split,
  copy,
  canHandOff = false,
  handOff = () => {},
  hatchIt = () => {},
}: {
  todo: ShownTodo;
  copied: boolean;
  drop: () => void;
  reopen: () => void;
  waitOnIt: () => void;
  split: () => void;
  copy: () => void;
  /** Somebody besides the person is on the list, so there is someone to hand the todo to. */
  canHandOff?: boolean;
  handOff?: (opener?: HTMLElement | null) => void;
  /** Opens the Hatch it sheet. */
  hatchIt?: (opener?: HTMLElement | null) => void;
}): TodoAction[] {
  const open = todo.state === 'open';
  // Only an open todo can be filed from: a closed one has no Hatch it at all, not a disabled one.
  const hatch: TodoAction[] = open ? [{ id: 'hatch-it', label: 'Hatch it', run: hatchIt, disabledWhy: todo.filing !== undefined ? FILING_WORDS : undefined }] : [];
  const first: TodoAction = open ? { id: 'drop', label: 'Drop', run: drop } : { id: 'reopen', label: 'Reopen', run: reopen };
  return [
    ...(todo.needsTicket === true ? [...hatch, first] : [first, ...hatch]),
    ...(open ? [{ id: 'wait-on-it', label: 'Wait on it', run: waitOnIt }] : []),
    ...(todo.state === 'open' ? [{ id: 'split', label: 'Split', run: split }] : []),
    {
      id: 'copy-link',
      label: copied ? 'Copied' : 'Copy link',
      run: copy,
      keepsOpen: true,
      announce: copied ? 'Link copied' : undefined,
      disabledWhy: todo.madeHere === true ? NO_LINK_WORDS : undefined,
    },
    // Only an open todo can be handed over: the server refuses a closed one, so it is left out, not disabled.
    ...(todo.state === 'open' && canHandOff ? [{ id: 'hand-off', label: 'Hand off', run: handOff }] : []),
  ];
}

/**
 * What can be done to `todo`, as `todoActions` reads it, with Drop and Reopen
 * made through `closing`, Wait on it and Split each asking its host to draw its own
 * sheet (`waitOnIt`, `onSplit`: the menu's own sheet shuts when an action runs, so
 * the host holds the one it opens), and Copy link holding its own **Copied** for a
 * moment. The one place a later way out is added. Empty while there is no todo yet.
 */
export function useTodoActions({
  todo,
  list,
  closing,
  waitOnIt,
  onSplit,
  canHandOff = false,
  onHandOff,
  onHatchIt,
}: {
  todo: ShownTodo | undefined;
  list: string;
  closing: Pick<Closing, 'drop' | 'reopen'>;
  /** Opens the sheet that finds a ticket; the screen draws it, so it holds its open state. */
  waitOnIt: () => void;
  onSplit: () => void;
  /** Somebody besides the person is on the list. */
  canHandOff?: boolean;
  /** Opens the hand-off sheet; `opener` is the control pressed. */
  onHandOff?: (opener?: HTMLElement | null) => void;
  /** Opens the Hatch it sheet; `opener` is the control pressed. */
  onHatchIt?: (opener?: HTMLElement | null) => void;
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
    waitOnIt,
    split: onSplit,
    copy: () => void copy(),
    canHandOff: canHandOff && onHandOff !== undefined,
    handOff: onHandOff,
    hatchIt: onHatchIt,
  });
}
