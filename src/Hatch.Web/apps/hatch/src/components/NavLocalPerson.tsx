import { useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { Link } from 'react-router-dom';
import { signOut } from '../api/client';
import { describeMe } from '../lib/me';
import { clearPeckDatabase, unsentOnPhone } from '@hatch/ui/peckPhone';
import { SIGN_IN_PATH, signInHref } from '@hatch/ui/signIn';
import { useMe } from '../lib/useMe';
import { UnsentSignOutDialog } from './UnsentSignOutDialog';

/**
 * What to say when Hatch does not know who is sitting here.
 *
 * No longer says what to set, because there is now somewhere to press: the
 * rendered hint carries a link to the Settings page beside this sentence. It
 * stays a single exported constant because it is also the tooltip, and a
 * tooltip cannot hold a link - so the sentence has to read on its own.
 */
export const UNNAMED_HINT = 'Hatch does not know your name.';

/**
 * Signs out, then empties Peck's database from this phone.
 *
 * The clear runs whether `signOut` succeeded or threw: a board that cannot reach
 * Hatch still has to leave nothing of the person on the phone. A clear that fails
 * is let go too, so the person still reaches sign-in. Its parts are passed in so
 * the order can be tested with no browser.
 */
export async function signOutAndClear({
  signOut: leave,
  clear,
}: {
  signOut: () => Promise<unknown>;
  clear: () => Promise<unknown>;
}): Promise<void> {
  try {
    await leave();
  } catch {
    // The grant may already be gone; sign in is the right place either way.
  }
  try {
    await clear();
  } catch {
    // Nothing more can be done about a database that will not delete.
  }
}

/**
 * Whether a press of Sign out leaves with no question or asks first.
 *
 * With nothing unsent it leaves at once; with changes unsent it asks instead of
 * leaving, so the person's own choice decides whether they are lost. Pulled out
 * of `press` so the board's own choice is pinned by a test with no browser.
 */
export function decideSignOut({
  countUnsent,
  leave,
  ask,
}: {
  countUnsent: number;
  leave: () => void;
  ask: (unsent: number) => void;
}): void {
  if (countUnsent === 0) {
    leave();
  } else {
    ask(countUnsent);
  }
}

/**
 * Who Hatch thinks is at this browser, behind the gear - in both modes.
 *
 * The local person with the hint to name themselves when the wall is off; the
 * signed-in person with a Sign out when it is up. A browser that has not
 * signed in gets just the Sign in link, with no name. Draws nothing for a
 * caller that is nobody at all (a key or runner). What it says comes from `useMe`, read once by the provider
 * above the routes.
 *
 * Sign out also clears Peck's database from this phone, asking first when Peck
 * holds changes that have not been sent.
 */
export function NavLocalPerson() {
  const view = describeMe(useMe().me);
  // How many changes are unsent, while the dialog asks; null when it is shut.
  const [asking, setAsking] = useState<number | null>(null);
  // A second press while the count is being read, or the sign-out is running, does nothing.
  const busy = useRef(false);

  if (view === null) return null;

  const signOutAndLeave = async () => {
    await signOutAndClear({ signOut, clear: () => clearPeckDatabase(indexedDB) });
    location.replace(SIGN_IN_PATH);
  };

  const press = async () => {
    if (busy.current) return;
    busy.current = true;
    const unsent = await unsentOnPhone(indexedDB);
    decideSignOut({
      countUnsent: unsent,
      leave: () => void signOutAndLeave(),
      ask: (count) => {
        setAsking(count);
        busy.current = false;
      },
    });
  };

  const lose = () => {
    if (busy.current) return;
    busy.current = true;
    setAsking(null);
    void signOutAndLeave();
  };

  return (
    <span
      className={`hatch-local-person${view.showHint ? ' hatch-local-person-unnamed' : ''}`}
      title={view.showHint ? UNNAMED_HINT : undefined}
    >
      {view.name ? <span className="hatch-local-person-name">{view.name}</span> : null}
      {/* The hint is drawn as well as being the tooltip: an operator who has
          just started Hatch for the first time is exactly the person who will
          not think to hover over their own name. */}
      {view.showHint ? (
        <span className="hatch-local-person-hint">
          {UNNAMED_HINT} <Link to="/settings">Set it</Link>
        </span>
      ) : null}
      {view.showSignOut ? (
        <button type="button" className="hatch-sign-out" onClick={() => void press()}>
          Sign out
        </button>
      ) : null}
      {asking !== null && typeof document !== 'undefined'
        ? createPortal(
            <UnsentSignOutDialog unsent={asking} onStay={() => setAsking(null)} onLose={lose} />,
            document.body,
          )
        : null}
      {/* A plain document navigation, not a route: it leaves the SPA for the
          sign-in shell, the same reason the Docs row in App.tsx is an anchor. */}
      {view.showSignIn ? (
        <a className="hatch-sign-in" href={signInHref()}>
          Sign in
        </a>
      ) : null}
    </span>
  );
}
