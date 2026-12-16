/**
 * A Sort choice waiting out its Undo window, kept where a page load cannot
 * lose it (HA-3371).
 *
 * Sort holds a choice in React state for five seconds, then sends it through
 * `keep.change`, which saves it to the phone's database in several steps. A
 * reload, a closed tab or a hard load stops the page partway through those
 * steps, so sending from `pagehide` does not reach the database: a browser test
 * saw the choice never arrive. A write to `localStorage` is one synchronous
 * step, so the choice is written there the moment it is made, taken out when
 * it is sent or taken back, and what is still there when Peck next starts is
 * sent then, on whichever page it opens.
 */

import type { ChangeInput } from '../keep';

const KEY = 'peck.sort.held';

type Store = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>;

/** The store of this browser, or nothing where there is none (a private window may refuse it). */
export const heldStore = (): Store | null => {
  try {
    return globalThis.localStorage ?? null;
  } catch {
    return null;
  }
};

/** Keeps the choice's changes, in the order they are sent, in place of any kept before. */
export function stashHeld(store: Store | null, changes: ChangeInput[]): void {
  try {
    store?.setItem(KEY, JSON.stringify(changes));
  } catch {
    // The page may still send it itself; only a reload inside the window is then lost.
  }
}

/** Takes the kept choice out: it is being sent, or was taken back. */
export function clearHeld(store: Store | null): void {
  try {
    store?.removeItem(KEY);
  } catch {
    // Nothing kept, or nothing to take out.
  }
}

/**
 * Sends what a page load left kept, in order. It is taken out first, so a
 * choice is sent once however many windows start; one the phone refuses is let go.
 */
export async function replayHeld(store: Store | null, send: (change: ChangeInput) => Promise<unknown>): Promise<void> {
  let changes: ChangeInput[] = [];
  try {
    const kept = store?.getItem(KEY);
    if (kept) changes = JSON.parse(kept) as ChangeInput[];
  } catch {
    changes = [];
  }
  clearHeld(store);
  if (!Array.isArray(changes)) return;
  try {
    for (const change of changes) await send(change);
  } catch {
    // Refused (another person's phone, a todo gone): the todo stays as Hatch has it.
  }
}
