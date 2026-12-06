import type { Stretch } from '../keep';

/** Where `/peck/` opens when a stretch was left open: the list and the todo it names. */
export type FocusTarget = { list: string; todo: string };

/**
 * Whether `/peck/` goes straight to focus: where a stretch is open, and not already once in this launch.
 * `already` is whether this launch has done so. A launch is one load of the page, so a module-level flag
 * is the right length of memory: after that the person has chosen to be on the list.
 */
export function focusToResume({ stretch, already }: { stretch: Stretch | undefined; already: boolean }): FocusTarget | null {
  if (!stretch || already) return null;
  return { list: stretch.list, todo: stretch.todo };
}

// Whether this load of the page has gone to focus by itself.
let resumedThisLaunch = false;

/** Asks where `/peck/` goes now, and remembers that it has gone where it does. Take it only where it is acted on. */
export function takeLaunchFocus(stretch: Stretch | undefined): FocusTarget | null {
  const target = focusToResume({ stretch, already: resumedThisLaunch });
  if (target) resumedThisLaunch = true;
  return target;
}

/** Forgets that it has, for a test that stands in for a fresh launch. */
export function forgetLaunch(): void {
  resumedThisLaunch = false;
}
