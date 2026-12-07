import type { PeckMe } from '../keep';

/**
 * What a marked-out phone does once it has signal and has asked Hatch who is
 * there. `named` means somebody signed in again, here or on another window
 * sharing this browser, so the marker is stale: clear it and start over.
 * `signed-out` and `refused` are Hatch itself saying there is no grant, so the
 * phone, which was signed out on purpose and holds nothing, goes to sign in.
 * `loading` is an answer still to come; `error` is an answer that cannot be
 * trusted either way. Both leave the plain page as it was.
 */
export type AfterSignedOut = 'signed-in-again' | 'go-to-sign-in' | 'stay';

export function afterSignedOut(me: PeckMe): AfterSignedOut {
  if (me.kind === 'named') return 'signed-in-again';
  if (me.kind === 'signed-out' || me.kind === 'refused') return 'go-to-sign-in';
  return 'stay';
}
