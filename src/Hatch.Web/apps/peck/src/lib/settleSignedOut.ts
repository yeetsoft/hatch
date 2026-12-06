import type { Marker, PeckMe } from '../keep';
import { afterSignedOut } from './afterSignedOut';

export interface SettleSignedOut {
  marker: Marker;
  settleOwed(): Promise<void>;
  readMe(): Promise<PeckMe>;
  clearMarker(): void;
  reload(): void;
  goToSignIn(): void;
  /** False once the caller has moved on, so a late answer is dropped. */
  live(): boolean;
}

/**
 * What Peck does about its sign-out marker once it has signal.
 *
 * While the marker is `owed`, Hatch has not yet been told, so nothing Hatch
 * says about who is signed in counts: the call is made again and that is all.
 * When it lands the marker becomes `done`, and this runs again with that.
 * Only a `done` marker is looked at against `/api/me`, and cleared if somebody
 * signed in again.
 */
export async function settleSignedOut(d: SettleSignedOut): Promise<void> {
  if (d.marker === 'none') return;
  if (d.marker === 'owed') {
    await d.settleOwed();
    return;
  }
  const answer = await d.readMe();
  if (!d.live()) return;
  switch (afterSignedOut(answer)) {
    case 'signed-in-again':
      d.clearMarker();
      d.reload();
      break;
    case 'go-to-sign-in':
      d.goToSignIn();
      break;
    case 'stay':
      break;
  }
}
