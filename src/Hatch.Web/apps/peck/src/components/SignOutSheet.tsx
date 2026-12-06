import { useEffect, useRef, useState, useSyncExternalStore, type Ref } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's
// component styles with it.
import { redirectToSignIn } from '@hatch/ui/signIn';
import { keep } from '../keep';
import { lastRefreshed } from '../lib/lastRefreshed';
import { createSignOutFlow, type SignOutState } from '../lib/signOutFlow';
import { Sheet } from './Sheet';

/** What the phone holds. Null until it has been read, or where it will not be. */
export type PhoneFacts = { lists: number; refreshed: string } | null;

export type SignOutBodyProps = {
  name: string;
  facts: PhoneFacts;
  state: SignOutState;
  /** How far this send has got, while sending. `of` is 0 before it knows. */
  progress: { sent: number; of: number };
  /** The button that takes the focus in an ask. Never the one that loses changes. */
  safeRef?: Ref<HTMLButtonElement>;
  /** The line that takes the focus while sending, when the buttons are gone. */
  progressRef?: Ref<HTMLParagraphElement>;
  onSignOut?: () => void;
  onSendFirst?: () => void;
  onLose?: () => void;
  onStay?: () => void;
};

const notSent = (unsent: number | null) => {
  if (unsent === null) return 'Peck cannot read what waits on this phone, so changes may not have been sent.';
  return unsent === 1 ? '1 change has not been sent.' : `${unsent} changes have not been sent.`;
};

const LEFT = { aside: 'Hatch set some of what you did aside.', unsent: 'Some could not be sent.' };

function Fact({ term, children, counted }: { term: string; children: string; counted?: boolean }) {
  return (
    <div>
      <dt>{term}</dt>
      <dd className={counted ? 'peck-count' : undefined}>{children}</dd>
    </div>
  );
}

/** What the sheet says and offers, for one state of the flow. */
export function SignOutBody({ name, facts, state, progress, safeRef, progressRef, onSignOut, onSendFirst, onLose, onStay }: SignOutBodyProps) {
  const lose = (
    <button type="button" className="peck-sheet-choice" onClick={onLose}>
      Sign out and lose them
    </button>
  );

  return (
    <>
      <dl className="peck-sheet-facts">
        <Fact term="Signed in as">{name}</Fact>
        <Fact term="Lists on this phone" counted>
          {facts ? String(facts.lists) : '–'}
        </Fact>
        <Fact term="Last refreshed" counted>
          {facts ? facts.refreshed : '–'}
        </Fact>
      </dl>
      {state.kind === 'clear' && (
        <div className="peck-sheet-actions">
          <button type="button" className="peck-button" onClick={onSignOut}>
            Sign out
          </button>
        </div>
      )}
      {state.kind === 'ask-send' && (
        <>
          <p>{notSent(state.unsent)}</p>
          <div className="peck-sheet-actions">
            <button key="send" ref={safeRef} type="button" className="peck-button" onClick={onSendFirst}>
              Send them first
            </button>
            {lose}
          </div>
        </>
      )}
      {state.kind === 'ask-stay' && (
        <>
          {state.after && <p role="alert">{LEFT[state.after]}</p>}
          <p>{notSent(state.unsent)}</p>
          <div className="peck-sheet-actions">
            <button key="stay" ref={safeRef} type="button" className="peck-button" onClick={onStay}>
              Stay signed in
            </button>
            {lose}
          </div>
        </>
      )}
      {state.kind === 'sending' && (
        <p ref={progressRef} role="status" tabIndex={-1}>
          {progress.of > 0 ? `Sending. ${progress.sent} of ${progress.of} sent.` : 'Sending.'}
        </p>
      )}
      {state.kind === 'signing-out' && <p role="status">Signing out.</p>}
    </>
  );
}

/** How many lists the phone holds and when they were last refreshed; read again as `keep` moves. */
function usePhoneFacts(version: number): PhoneFacts {
  const [facts, setFacts] = useState<PhoneFacts>(null);

  useEffect(() => {
    let live = true;
    void keep.shownLists().then(
      (lists) => {
        if (live) setFacts({ lists: lists.length, refreshed: lastRefreshed(lists) });
      },
      () => {
        // The phone's own storage failing, or signing out having shut it: what was read stays.
      },
    );
    return () => {
      live = false;
    };
  }, [version]);

  return facts;
}

/** The sheet behind the masthead's avatar: who is signed in, what the phone holds, and signing out. */
export function SignOutSheet({ name, onClose }: { name: string; onClose: () => void }) {
  const [flow] = useState(() =>
    createSignOutFlow({ leaving: keep.leaving, sendFirst: keep.sendFirst, signOut: keep.signOut, signedOut: redirectToSignIn }),
  );
  const state = useSyncExternalStore(flow.subscribe, flow.get, flow.get);
  const version = useSyncExternalStore(keep.subscribe, keep.version, keep.version);
  const facts = usePhoneFacts(version);
  const { gone, waitingAtStart } = keep.sendState();
  const safe = useRef<HTMLButtonElement>(null);
  const sending = useRef<HTMLParagraphElement>(null);

  useEffect(() => flow.open(), [flow]);

  // The dialog opens with the focus on Close. This runs after `Sheet`'s own
  // effect, being its parent's, and again each time the choice changes.
  useEffect(() => {
    (safe.current ?? sending.current)?.focus();
  }, [state]);

  return (
    <Sheet title="Your sign-in" onClose={onClose}>
      <SignOutBody
        name={name}
        facts={facts}
        state={state}
        progress={{ sent: gone, of: waitingAtStart }}
        safeRef={safe}
        progressRef={sending}
        onSignOut={() => void flow.signOut()}
        onSendFirst={() => void flow.sendFirst()}
        onLose={() => void flow.lose()}
        onStay={onClose}
      />
    </Sheet>
  );
}
