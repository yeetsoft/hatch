import { useEffect, useState } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { redirectToSignIn, signInHref } from '@hatch/ui/signIn';
import { AvatarButton } from './components/AvatarButton';
import { FocusScreen } from './components/FocusScreen';
import { ListScreen } from './components/ListScreen';
import { MeetingScreen } from './components/MeetingScreen';
import { NewListButton } from './components/NewListButton';
import { PeckMark } from './components/PeckMark';
import { SortScreen } from './components/SortScreen';
import { StatusStrip } from './components/StatusStrip';
import { StrangerBlock } from './components/StrangerBlock';
import { TodoPage } from './components/TodoPage';
import { readMe, keep, type PeckMe } from './keep';
import { clearAndCarryOn, signOutForOwner } from './lib/chooseForStranger';
import { leaveIfNothingKept } from './lib/leaveIfNothingKept';
import { listToOpen } from './lib/opening';
import { settleSignedOut } from './lib/settleSignedOut';
import { useMeeting } from './lib/useMeeting';
import { useRoute } from './lib/useRoute';
import { useSession } from './lib/useSession';
import { useShownLists } from './lib/useShownLists';
import { useStranger } from './lib/useStranger';

export function App() {
  const [me, setMe] = useState<PeckMe>({ kind: 'loading' });
  const shownLists = useShownLists();
  const marker = useSession();
  const stranger = useStranger();
  const route = useRoute();
  const running = useMeeting();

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
  if (route.kind === 'sort' && marker === 'none' && !stranger) {
    return <SortScreen listKey={route.key} />;
  }
  if (route.kind === 'meeting' && marker === 'none' && !stranger) {
    return <MeetingScreen listKey={route.list} />;
  }
  if (route.kind === 'focus' && marker === 'none' && !stranger) {
    // Keyed by the list alone: Done and Not now move from one todo to the next within one screen, which keeps the todos passed over.
    return <FocusScreen key={route.list} list={route.list} todoRef={route.ref} />;
  }

  // `/peck/` opens a list: the one used last, else the first by name. It waits for the phone's own answer, not for Hatch's,
  // so it opens with no signal, and the wrong list is never drawn first. A meeting running on the phone is opened instead:
  // the back arrow is the way out of it, and the banner on the list the way back.
  const ready = marker === 'none' && !stranger && shownLists.ready && running.ready;
  const meeting = ready && running.ready ? running.meeting : undefined;
  const meetingOpens = meeting !== undefined && shownLists.ready && shownLists.lists.some((list) => list.key === meeting.list);
  if (route.kind === 'home' && ready && meeting && meetingOpens) {
    return <MeetingScreen listKey={meeting.list} />;
  }
  const opening = ready && shownLists.ready ? listToOpen(shownLists.lists, shownLists.last) : undefined;
  if (route.kind === 'home' && opening !== undefined) {
    return <ListScreen listKey={opening} />;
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
            {shownLists.ready && (
              <section className="peck-card">
                <p>You're not in a list yet.</p>
                <NewListButton />
              </section>
            )}
            <a className="peck-button" href="/docs/peck">
              See what's next for Peck
            </a>
          </>
        )}
      </main>
    </>
  );
}
