import { useEffect, useState } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { redirectToSignIn, signInHref } from '@hatch/ui/signIn';
import { AvatarButton } from './components/AvatarButton';
import { PeckMark } from './components/PeckMark';
import { StatusStrip } from './components/StatusStrip';
import { StrangerBlock } from './components/StrangerBlock';
import { readMe, keep, type PeckMe } from './keep';
import { afterSignedOut } from './lib/afterSignedOut';
import { clearAndCarryOn, signOutForOwner } from './lib/chooseForStranger';
import { leaveIfNothingKept } from './lib/leaveIfNothingKept';
import { useSession } from './lib/useSession';
import { useStranger } from './lib/useStranger';

export function App() {
  const [me, setMe] = useState<PeckMe>({ kind: 'loading' });
  const marker = useSession();
  const stranger = useStranger();

  useEffect(() => {
    let live = true;
    // A phone holding a copy keeps it, and does not leave on its own: the strip asks to sign in.
    void readMe()
      .then((answer) => leaveIfNothingKept(answer, () => keep.readLists(), () => void redirectToSignIn()))
      .then((answer) => {
        if (live) setMe(answer);
      });
    return () => {
      live = false;
    };
  }, []);

  useEffect(() => {
    if (marker === 'none' || !navigator.onLine) return;
    let live = true;
    void (async () => {
      if (marker === 'owed') await keep.settleOwed();
      const answer = await readMe();
      if (!live) return;
      switch (afterSignedOut(answer)) {
        case 'signed-in-again':
          keep.clearMarker();
          location.reload();
          break;
        case 'go-to-sign-in':
          redirectToSignIn();
          break;
        case 'stay':
          break;
      }
    })();
    return () => {
      live = false;
    };
  }, [marker]);

  return (
    <>
      <header className="peck-masthead">
        <PeckMark className="peck-mark" size={28} />
        <h1>Peck</h1>
        {marker === 'none' && !stranger && me.kind === 'named' && <AvatarButton name={me.name} />}
      </header>
      {marker === 'none' && <StatusStrip />}
      <main className="peck-page">
        {marker !== 'none' && (
          <>
            <h2 className="peck-headline">Signed out</h2>
            <p>Sign in when you have signal.</p>
            <p>
              <a href={signInHref()}>Sign in</a>
            </p>
          </>
        )}
        {marker === 'none' && (me.kind === 'signed-out' || me.kind === 'refused') && (
          <p>
            <a href={signInHref()}>Sign in</a>
          </p>
        )}
        {marker === 'none' && me.kind === 'error' && (
          <>
            <p role="alert">Couldn't reach Hatch.</p>
            <button type="button" className="peck-button" onClick={() => location.reload()}>
              Reload
            </button>
          </>
        )}
        {marker === 'none' && stranger && (
          <StrangerBlock
            stranger={stranger}
            onClear={() => clearAndCarryOn(keep, () => location.reload())}
            onSignOut={() => signOutForOwner(keep, () => void redirectToSignIn())}
          />
        )}
        {marker === 'none' && !stranger && me.kind === 'named' && (
          <>
            <h2 className="peck-headline">This Hatch has Peck.</h2>
            <p className="peck-label">Your lists</p>
            <section className="peck-card">
              <p>Nothing is here yet.</p>
              <p className="peck-muted">Lists and todos will show up here as Peck grows.</p>
            </section>
            <a className="peck-button" href="/docs/peck">
              See what's next for Peck
            </a>
          </>
        )}
      </main>
    </>
  );
}
