/**
 * Signing out on this phone: the marker that says so, and the pure choice of
 * what the sheet asks before it happens. The marker survives Peck closing, so
 * a phone that was signed out stays that way until somebody signs in again.
 */

/** `localStorage['peck-signed-out']`, behind `Session` so a test needs no browser. */
export const MARKER_KEY = 'peck-signed-out';

/** What `localStorage` does for the one key the marker lives at. */
export type Session = {
  read(): string | null;
  write(value: string): void;
  clear(): void;
};

/**
 * `none`: signed in, as every phone starts. `owed`: the phone has cleared
 * itself and is waiting to tell Hatch. `done`: Hatch has been told, or
 * answered in a way that makes telling it again pointless (a 401: it already
 * agrees there is no grant).
 */
export type Marker = 'none' | 'owed' | 'done';

export function readMarker(session: Session): Marker {
  const value = session.read();
  return value === 'owed' || value === 'done' ? value : 'none';
}

export function writeMarker(session: Session, marker: 'owed' | 'done'): void {
  session.write(marker);
}

export function clearMarker(session: Session): void {
  session.clear();
}

/** What signing out would leave behind, and whether there is signal to send it first. */
export type Leaving = {
  /** The queue of changes waiting to be sent. */
  waiting: number;
  /** Changes Hatch set aside: unsent too, since they are lost the same way. */
  aside: number;
  signal: boolean;
};

export type SignOutChoice =
  /** Nothing waits: sign out at once. */
  | 'clear'
  /** Something waits, and there is signal to send it first. */
  | 'ask-send'
  /** Something waits, and there is no signal to send it. */
  | 'ask-stay';

export function decideSignOut(leaving: Leaving): SignOutChoice {
  if (leaving.waiting + leaving.aside === 0) return 'clear';
  return leaving.signal ? 'ask-send' : 'ask-stay';
}
