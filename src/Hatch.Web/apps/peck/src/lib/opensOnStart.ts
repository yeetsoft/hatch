import type { Standing } from './standing';

/**
 * Whether the signed-out sheet opens by itself: when the state begins, and only
 * once in a launch. After that the person opens it with a tap. `already` is
 * whether this launch has opened it. A launch is one load of the page, so a
 * module-level flag in the screen is the right length of memory.
 */
export function opensOnStart(previous: Standing, next: Standing, already: boolean): boolean {
  return next.kind === 'signed-out' && previous.kind !== 'signed-out' && !already;
}

// Whether the sheet has opened by itself in this load of the page.
let openedThisLaunch = false;

/** Asks whether the sheet opens now, and remembers that it has where it does. */
export function takeOpening(previous: Standing, next: Standing): boolean {
  if (!opensOnStart(previous, next, openedThisLaunch)) return false;
  openedThisLaunch = true;
  return true;
}

/** Forgets that it has, for a test that stands in for a fresh launch. */
export function forgetLaunch(): void {
  openedThisLaunch = false;
}
