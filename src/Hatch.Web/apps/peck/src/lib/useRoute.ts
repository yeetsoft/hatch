import { useSyncExternalStore } from 'react';
import { routeOf, type Route } from './route';

// The browser's own scroll restoration fights `rememberScroll`'s, racing it on
// every back and forward; manual is this hook's alone to do, once, on load.
if (typeof history !== 'undefined' && 'scrollRestoration' in history) {
  try {
    history.scrollRestoration = 'manual';
  } catch {
    // Not every embedder lets a page set this.
  }
}

/**
 * Carried on a history entry this hook made, so `goBack` knows whether the
 * browser's own back stays inside Peck - opened straight to a todo's address,
 * there is nothing of Peck's to go back to. `scrollY` is the list's, saved
 * just before leaving it for one of its todos (`rememberScroll`).
 */
type NavState = { peck: true; scrollY?: number };

const isOurs = (state: unknown): state is NavState => typeof state === 'object' && state !== null && (state as NavState).peck === true;

const listeners = new Set<() => void>();
const notify = () => listeners.forEach((listener) => listener());

function subscribe(listener: () => void): () => void {
  const onPop = () => listener();
  window.addEventListener('popstate', onPop);
  listeners.add(listener);
  return () => {
    window.removeEventListener('popstate', onPop);
    listeners.delete(listener);
  };
}

// Cached so `getSnapshot` answers the same object while the address has not
// moved: a fresh one every call would never pass useSyncExternalStore's own
// check for whether anything changed, which schedules the re-render that asks
// again, forever.
let cached: { pathname: string; route: Route } | null = null;

function getSnapshot(): Route {
  const pathname = location.pathname;
  if (!cached || cached.pathname !== pathname) cached = { pathname, route: routeOf(pathname) };
  return cached.route;
}

/** Pushes a new address, without a full page load, and tells every reader of `useRoute`. */
export function go(path: string): void {
  history.pushState({ peck: true } satisfies NavState, '', path);
  notify();
}

/**
 * Swaps the current address for another, without growing the history, and tells
 * every reader of `useRoute`. The entry's state is kept as it was, so a back
 * from here still knows whether it stays inside Peck.
 */
export function replace(path: string): void {
  history.replaceState(history.state, '', path);
  notify();
}

/**
 * Back to the list a todo's page is about. The browser's own back where this
 * hook put the todo's own address there itself, so the list's scroll position
 * comes back with it; a push to the list fresh otherwise, since there is
 * nothing of Peck's behind this address to return to.
 */
export function goBack(listPath: string): void {
  if (isOurs(history.state)) history.back();
  else go(listPath);
}

/** Saves where the list sits, on its own history entry, before leaving it for one of its todos. */
export function rememberScroll(scrollY: number): void {
  const state = isOurs(history.state) ? history.state : ({ peck: true } satisfies NavState);
  history.replaceState({ ...state, scrollY } satisfies NavState, '', location.pathname + location.search);
}

/** The scroll position saved before this address was left, if this is the entry it was saved on. */
export function scrollToRestore(): number | undefined {
  return isOurs(history.state) ? history.state.scrollY : undefined;
}

const search = () => location.search;
const noSearch = () => '';

/** The address's query, `?` and all. `useRoute` answers by path alone, so a screen whose query matters reads it here. */
export function useSearch(): string {
  return useSyncExternalStore(subscribe, search, noSearch);
}

/** The route the address bar names, read fresh on every one of this hook's own navigations and on the browser's back and forward. */
export function useRoute(): Route {
  return useSyncExternalStore(subscribe, getSnapshot, getSnapshot);
}
