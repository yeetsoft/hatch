import type { PeckMe } from '../keep';

/**
 * What a marked-out phone does once it has signal and has asked Hatch who is
 * there. `named` means somebody signed in again, here or on another window
 * sharing this browser, so the marker is stale: clear it and start over.
 * `signed-out` is Hatch itself agreeing there is no grant. `loading` is a 401
 * or pending-approval already sending the browser to sign in; `error` is an
 * answer that cannot be trusted either way. Both leave the plain page as it was.
 */
export type AfterSignedOut = 'signed-in-again' | 'go-to-sign-in' | 'stay';

export function afterSignedOut(me: PeckMe): AfterSignedOut {
  if (me.kind === 'named') return 'signed-in-again';
  if (me.kind === 'signed-out') return 'go-to-sign-in';
  return 'stay';
}
