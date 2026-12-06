import { useEffect, useState } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { redirectToSignIn, signInHref } from '@hatch/ui/signIn';
import { AvatarButton } from './components/AvatarButton';
import { ListScreen } from './components/ListScreen';
import { PeckMark } from './components/PeckMark';
import { StatusStrip } from './components/StatusStrip';
import { StrangerBlock } from './components/StrangerBlock';
import { TodoPage } from './components/TodoPage';
import { readMe, keep, type PeckMe, type ShownList } from './keep';
import { clearAndCarryOn, signOutForOwner } from './lib/chooseForStranger';
import { leaveIfNothingKept } from './lib/leaveIfNothingKept';
import { settleSignedOut } from './lib/settleSignedOut';
import { useRoute } from './lib/useRoute';
import { useSession } from './lib/useSession';
import { useStranger } from './lib/useStranger';

export function App() {
  const [me, setMe] = useState<PeckMe>({ kind: 'loading' });
  const [lists, setLists] = useState<ShownList[]>([]);
  const marker = useSession();
  const stranger = useStranger();
  const route = useRoute();

  useEffect(() => {
    let live = true;
    void keep.shownLists().then((found) => {
      if (live) setLists(found);
    });
    return () => {
      live = false;
    };
  }, []);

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
    void settleSignedOut({
      marker,
      settleOwed: () => keep.settleOwed(),
      readMe,
      clearMarker: () => keep.clearMarker(),
      reload: () => location.reload(),
      goToSignIn: () => void redirectToSignIn(),
      live: () => live,
    });
    return () => {
      live = false;
    };
  }, [marker]);

  // The list screen and the todo's page draw whatever `me` is, offline included: a key kept on the phone needs no
  // sign-in to read. Signing out and another person's lists still take the plain page and the stranger block,
  // whichever route this is.
  if (route.kind === 'todo' && marker === 'none' && !stranger) {
    return <TodoPage list={route.list} todoRef={route.ref} />;
  }
  if (route.kind === 'list' && marker === 'none' && !stranger) {
    return <ListScreen listKey={route.key} />;
  }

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
              {lists.length === 0 ? (
                <>
                  <p>Nothing is here yet.</p>
                  <p className="peck-muted">Lists and todos will show up here as Peck grows.</p>
                </>
              ) : (
                <ul className="peck-home-lists">
                  {lists.map((list) => (
                    <li key={list.key}>
                      <a href={`/peck/lists/${list.key}`}>{list.full.name}</a>
                    </li>
                  ))}
                </ul>
              )}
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
