/* What a tab does when a piece of the page it has to load is gone, which is
   what an open board meets after Hatch is redeployed: the tab was built with
   files the new copy no longer serves. Vite says so with `vite:preloadError`.

   The tab reloads once, so the person lands on the new copy with no error. It
   does not reload where the page holds text the person has not saved - it says
   a newer Hatch is running and lets them choose - and it never reloads twice in
   a row, so a tab that meets both builds during a rollout cannot loop.

   Nothing here reads the server's revision: a page that is behind, or cannot
   tell, is not a reason to reload (HA-170 rejected that, for the loop it makes
   in a rollout). Only a file that failed to load is. */

import { holdsUnsavedText } from './unsavedText';

export const RELOAD_AT_KEY = 'hatch.deploy-reload-at';

/** A second failure inside this long after a reload surfaces instead of reloading again. */
export const RELOAD_GUARD_MS = 60_000;

export type PreloadDecision = 'reload' | 'offer' | 'fail';

export function decidePreloadFailure(input: {
  holdsUnsaved: boolean;
  /** When this tab last reloaded for this, in ms; absent when it has not. */
  lastReloadAt: number | undefined;
  now: number;
}): PreloadDecision {
  if (input.lastReloadAt !== undefined && input.now - input.lastReloadAt < RELOAD_GUARD_MS) return 'fail';
  return input.holdsUnsaved ? 'offer' : 'reload';
}

// ---- The offer ----

let offered = false;
const listeners = new Set<() => void>();

export const newerHatchOffered = (): boolean => offered;

export function subscribeNewerHatch(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

function offer(): void {
  if (offered) return;
  offered = true;
  listeners.forEach((l) => l());
}

// ---- The listener ----

interface PreloadWindow {
  addEventListener(type: 'vite:preloadError', listener: () => void): void;
  location: { reload(): void };
}

type TabStorage = Pick<Storage, 'getItem' | 'setItem'>;

/** `sessionStorage`, or null where reaching it throws (a locked-down browser). */
export function tabStorage(): TabStorage | null {
  try {
    return window.sessionStorage;
  } catch {
    return null;
  }
}

function readReloadAt(storage: TabStorage | null): number | undefined {
  try {
    const raw = storage?.getItem(RELOAD_AT_KEY);
    const at = raw == null ? NaN : Number(raw);
    return Number.isFinite(at) ? at : undefined;
  } catch {
    return undefined;
  }
}

/** Stores when this tab reloaded. False where it could not: a tab that cannot
    remember it reloaded could reload forever, so it offers instead. */
function writeReloadAt(storage: TabStorage | null, at: number): boolean {
  if (storage === null) return false;
  try {
    storage.setItem(RELOAD_AT_KEY, String(at));
    return storage.getItem(RELOAD_AT_KEY) === String(at);
  } catch {
    return false;
  }
}

export function installPreloadRecovery(
  win: PreloadWindow,
  storage: TabStorage | null,
  holds: () => boolean = holdsUnsavedText,
  now: () => number = Date.now,
): void {
  win.addEventListener('vite:preloadError', () => {
    const at = now();
    const decision = decidePreloadFailure({ holdsUnsaved: holds(), lastReloadAt: readReloadAt(storage), now: at });
    // The event is never cancelled, whatever is decided. Vite treats a cancelled
    // one as handled and hands the caller `undefined` in place of the module,
    // which the editor reads `.editor` off and crashes the page. Left alone,
    // the import rejects and each caller's own "didn't load" line shows, which
    // is what a held page keeps and a reloading page shows for a moment.
    if (decision === 'fail') return;
    if (decision === 'offer' || !writeReloadAt(storage, at)) {
      offer();
      return;
    }
    win.location.reload();
  });
}
