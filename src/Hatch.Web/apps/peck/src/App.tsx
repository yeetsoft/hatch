import { useEffect, useState, type ReactNode } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { redirectToSignIn, signInHref } from '@hatch/ui/signIn';
import { AvatarButton } from './components/AvatarButton';
import { ClockedInBar } from './components/ClockedInBar';
import { ClockInButton } from './components/ClockInButton';
import { FocusScreen } from './components/FocusScreen';
import { HatchEntry } from './components/HatchEntry';
import { ListScreen } from './components/ListScreen';
import { LongStretchSheet } from './components/LongStretchSheet';
import { MeetingReview } from './components/MeetingReview';
import { MeetingScreen } from './components/MeetingScreen';
import { NewListButton } from './components/NewListButton';
import { NoteScreen } from './components/NoteScreen';
import { PeckMark } from '@hatch/ui/peckMarkIcon';
import { ReportScreen } from './components/ReportScreen';
import { SessionEndedCard } from './components/SessionEndedCard';
import { SortScreen } from './components/SortScreen';
import { StatusStrip } from './components/StatusStrip';
import { StrangerBlock } from './components/StrangerBlock';
import { SessionScreen } from './components/SessionScreen';
import { AddSessionScreen } from './components/AddSessionScreen';
import { TimeScreen } from './components/TimeScreen';
import { TimeLink } from './components/TimeLink';
import { TodoPage } from './components/TodoPage';
import { readMe, keep, type PeckMe } from './keep';
import { clearAndCarryOn, signOutForOwner } from './lib/chooseForStranger';
import { takeLaunchFocus } from './lib/launchFocus';
import { leaveIfNothingKept } from './lib/leaveIfNothingKept';
import { listToOpen } from './lib/opening';
import { focusPath } from './lib/route';
import { settleSignedOut } from './lib/settleSignedOut';
import { useMeeting } from './lib/useMeeting';
import { replace, useRoute } from './lib/useRoute';
import { useOwed } from './lib/useOwed';
import { useSession } from './lib/useSession';
import { useShownLists } from './lib/useShownLists';
import { useStranger } from './lib/useStranger';

/**
 * Every screen, with the bar that says the person is clocked in over it, and the card that follows a clock-out.
 * They draw nothing where there is no session to show, where Peck is signed out and for another person's phone,
 * and they sit outside `Routes` so that the meeting screens, which draw through no wrapper, carry them too.
 */
export function App() {
  return (
    <>
      <ClockedInBar />
      <SessionEndedCard />
      <Routes />
    </>
  );
}

function Routes() {
  const [me, setMe] = useState<PeckMe>({ kind: 'loading' });
  const shownLists = useShownLists();
  const marker = useSession();
  const stranger = useStranger();
  const route = useRoute();
  const running = useMeeting();
  // Whether this launch has looked for a stretch left open: `/peck/` waits for it, so the list is never drawn first and then left.
  const [lookedForStretch, setLookedForStretch] = useState(false);
  const atHome = route.kind === 'home' && marker === 'none' && !stranger && shownLists.ready;
  const heldLists = shownLists.ready ? shownLists.lists : null;
  // The oldest stretch owed an answer, on every route: the sheet comes before anything else, so a launch shows it at once.
  const owed = useOwed();
  const oldestOwed = owed?.[0] ?? null;

  /** `node`, with the sheet for the oldest owed stretch over it, where one is owed. Every route draws through this. */
  function withOwed(node: ReactNode): ReactNode {
    return (
      <>
        {node}
        {oldestOwed && <LongStretchSheet owed={oldestOwed} onAnswer={(answer) => void keep.answerOwed(oldestOwed.id, answer).catch(() => {})} />}
      </>
    );
  }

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

  // A stretch left open on the phone takes `/peck/` to focus on its todo, once in a launch; with none, or after, to a list as before.
  // A meeting running on the phone wins over either: it waits for the meeting to be known too, and skips the redirect to focus
  // where one is about to open.
  useEffect(() => {
    if (!atHome || lookedForStretch || !running.ready) return;
    const runningMeeting = running.meeting;
    if (runningMeeting && heldLists?.some((list) => list.key === runningMeeting.list)) {
      setLookedForStretch(true);
      return;
    }
    let live = true;
    void (async () => {
      let target = null;
      try {
        const open = await keep.stretch();
        // A list the phone no longer holds has no focus to open: its stretch is ended, so it is never stuck.
        if (open && heldLists && !heldLists.some((list) => list.key === open.list)) {
          await keep.endStretch();
        } else if (live) {
          target = takeLaunchFocus(open);
        }
      } catch {
        // A phone that cannot read its own copy opens the list as before.
      }
      if (!live) return;
      if (target) replace(focusPath(target.list, target.todo));
      setLookedForStretch(true);
    })();
    return () => {
      live = false;
    };
    // The lists are read at the moment the answer is in; only being at home, and knowing the meeting, matters here.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [atHome, lookedForStretch, running.ready]);

  // The list screen and the todo's page draw whatever `me` is, offline included: a key kept on the phone needs no
  // sign-in to read. Signing out and another person's lists still take the plain page and the stranger block,
  // whichever route this is.
  if (route.kind === 'todo' && marker === 'none' && !stranger) {
    return withOwed(<TodoPage list={route.list} todoRef={route.ref} />);
  }
  if (route.kind === 'list' && marker === 'none' && !stranger) {
    return withOwed(<ListScreen listKey={route.key} />);
  }
  if (route.kind === 'sort' && marker === 'none' && !stranger) {
    return withOwed(<SortScreen listKey={route.key} />);
  }
  if (route.kind === 'report' && marker === 'none' && !stranger) {
    return withOwed(<ReportScreen key={route.key} listKey={route.key} />);
  }
  if (route.kind === 'note' && marker === 'none' && !stranger) {
    return withOwed(<NoteScreen />);
  }
  if (route.kind === 'time' && marker === 'none' && !stranger) {
    return withOwed(<TimeScreen />);
  }
  if (route.kind === 'newSession' && marker === 'none' && !stranger) {
    return withOwed(<AddSessionScreen />);
  }
  if (route.kind === 'session' && marker === 'none' && !stranger) {
    return withOwed(<SessionScreen key={route.id} id={route.id} />);
  }
  if (route.kind === 'meeting' && marker === 'none' && !stranger) {
    return <MeetingScreen listKey={route.list} />;
  }
  if (route.kind === 'meetingReview' && marker === 'none' && !stranger) {
    return <MeetingReview listKey={route.list} />;
  }
  if (route.kind === 'focus' && marker === 'none' && !stranger) {
    // Keyed by the list alone: Done and Not now move from one todo to the next within one screen, which keeps the todos passed over.
    return withOwed(<FocusScreen key={route.list} list={route.list} todoRef={route.ref} />);
  }

  // `/peck/` opens a list: the one used last, else the first by name. It waits for the phone's own answer, not for Hatch's,
  // so it opens with no signal, and the wrong list is never drawn first. A meeting running on the phone opens instead:
  // the back arrow is the way out of it, and the banner on the list the way back.
  if (atHome && (!lookedForStretch || !running.ready)) return withOwed(null);
  const meeting = running.ready ? running.meeting : undefined;
  const meetingOpens = meeting !== undefined && heldLists !== null && heldLists.some((list) => list.key === meeting.list);
  if (route.kind === 'home' && atHome && meetingOpens && meeting) {
    return <MeetingScreen listKey={meeting.list} />;
  }
  const opening = atHome ? listToOpen(shownLists.lists, shownLists.last) : undefined;
  if (route.kind === 'home' && opening !== undefined) {
    return withOwed(<ListScreen listKey={opening} />);
  }

  return withOwed(
    <>
      <header className="peck-masthead">
        <PeckMark className="peck-mark" size={28} />
        <HatchEntry />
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
                <div className="peck-card-actions">
                  <NewListButton />
                  <ClockInButton />
                  <TimeLink className="peck-button peck-button--quiet" />
                </div>
              </section>
            )}
            <a className="peck-button" href="/docs/peck">
              See what's next for Peck
            </a>
          </>
        )}
      </main>
    </>,
  );
}
