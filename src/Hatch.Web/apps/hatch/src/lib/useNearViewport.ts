import { useEffect, useState } from 'react';

/** How far below the edge of what is seen a place counts as near: far enough
    that a read started there has landed by the time a person scrolls to it. */
export const NEAR_MARGIN = '400px';

/**
 * The nearest ancestor that scrolls on its own, or null where the page itself
 * does. An observer's margin only widens the root it is given: a target inside
 * a scrolling box is clipped to that box first, so the box has to be the root
 * for the margin to reach past its edge.
 */
export function scrollerOf<T extends { parentElement: T | null }>(el: T, overflowOf: (el: T) => string): T | null {
  for (let at = el.parentElement; at; at = at.parentElement) {
    if (/auto|scroll|overlay/.test(overflowOf(at))) return at;
  }
  return null;
}

const observable = () => typeof IntersectionObserver !== 'undefined';

/**
 * Whether `el` has come within {@link NEAR_MARGIN} of being seen, once. It
 * answers false until then and true from then on, until `resetOn` changes -
 * the issue page passes the issue's key, so the next issue starts unread.
 *
 * Where there is no observer (a test, an old browser) it answers true at once,
 * so what waits on it reads rather than never reading.
 */
export function useNearViewport(el: Element | null, resetOn: string): boolean {
  const [nearFor, setNearFor] = useState<string | null>(null);

  useEffect(() => {
    if (!el) return;
    if (!observable()) return;
    const root = scrollerOf(el as HTMLElement, (at) => getComputedStyle(at).overflowY);
    const watcher = new IntersectionObserver(
      (entries) => {
        if (!entries.some((e) => e.isIntersecting)) return;
        setNearFor(resetOn);
        watcher.disconnect();
      },
      { root, rootMargin: NEAR_MARGIN },
    );
    watcher.observe(el);
    return () => watcher.disconnect();
  }, [el, resetOn]);

  return !observable() || nearFor === resetOn;
}
