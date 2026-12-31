import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { Ref } from 'react';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { moveIssue, setPriority } from '../api/client';
import { appHref } from '../lib/basename';
import { scopedDreamHref } from '../lib/remand';
import { scopedPath } from '../lib/scope';
import { useScope } from '../lib/useScope';
import { useStandalone } from '../lib/viewport';
import {
  age,
  cascadeClause,
  cascadeOrder,
  canUndo,
  clockHeld,
  counting,
  dismiss,
  newestUndoable,
  raise,
  raiseMove,
  raisePark,
  raiseRemand,
  raiseSplit,
  settle,
  undoneNote,
  withCascade,
} from '../lib/confirmations';
import type {
  Confirmation,
  MovedConfirmation,
  ParkedConfirmation,
  RemandedConfirmation,
  SplitConfirmation,
} from '../lib/confirmations';
import { readLifetime } from '../lib/confirmationLifetime';
import { HttpError, message } from '../lib/errors';
import { currentPlatform, undoShortcutLabel } from '../lib/shortcuts';
import { IssueConfirmationsContext } from '../lib/useIssueConfirmations';
import type { IssueConfirmations } from '../lib/useIssueConfirmations';

/** How often the clock looks. Fine enough that a chicklet leaves within a
    quarter of a second of its time, coarse enough to cost nothing. */
const TICK_MS = 250;

/**
 * What the corner of the window says about issues filed, and cards moved, in
 * this tab.
 *
 * Filing used to end in silence: the dialog closed, the board reloaded, and the
 * card was somewhere in the leftmost column among the rest - no key to copy,
 * nothing to open, and no record at all of the second one once the third was
 * filed. So every filing raises a chicklet with the key, the title and a link
 * that opens the issue in a new tab, and they stack rather than replace one
 * another. A drop into another column raises one too, saying from where to
 * where, with an Undo on it: a card dragged one lane too far should cost a
 * keystroke, not a hunt for where it came from. A card paused from the board
 * leaves its column, so it raises one too, saying it is parked, with the same
 * Undo.
 *
 * Each stays for the lifetime the operator chose on the Settings page - 15
 * seconds unless they said otherwise, or until closed if they said Never - and
 * is closed by the clock as if its × were pressed. A timeout is a confirmation
 * that can expire while the operator is looking at something else, so the clock
 * is held for as long as the pointer or keyboard focus is in the corner, a
 * dialog is open, or the tab is hidden; see `clockHeld`. It holds the whole
 * stack, not the chicklet under the pointer, because the list is drawn
 * `column-reverse` and one closing below would slide the ones above it down
 * under a click aimed at something else.
 *
 * Every chicklet is the same width, and a new kind must be too. The width
 * belongs to the list (see App.css), and `Chicklet` is the only frame there is:
 * a new kind of chicklet is a new body inside it, never a new frame.
 *
 * Local to this app rather than in @hatch/ui: that package's barrel puts every
 * component's CSS in every consuming app's bundle, and there is exactly one
 * consumer of this. It moves the way Modal did - when a second app wants it.
 *
 * The context itself and the hook that reads it are in
 * lib/useIssueConfirmations.ts - see the note there on why they are not here.
 *
 * The provider sits above <Routes> rather than inside a page, because a
 * chicklet held in BoardPage's state would vanish the moment the operator
 * clicked through to the issue they just filed - which is the first thing
 * anybody does with it. It is also why the provider, and not the board, sends
 * the undo: the button works on whatever page the chicklet is showing on. The
 * keyboard shortcut is the board's alone (see BoardPage), so a keystroke made
 * while reading an issue cannot rearrange a board nobody is looking at.
 */
export function ConfirmationsProvider({ children }: { children: ReactNode }) {
  const [stack, setStack] = useState<Confirmation[]>([]);
  /* The stack as of the last change, kept alongside the state. The keyboard
     handler and an undo in flight both need the current stack without
     depending on a render, and two presses inside one frame must each see what
     the first did - which is why every change goes through `change`, not
     through setStack. */
  const held = useRef<Confirmation[]>([]);
  const change = useCallback((f: (prev: Confirmation[]) => Confirmation[]) => {
    held.current = f(held.current);
    setStack(held.current);
  }, []);

  const region = useRef<HTMLDivElement>(null);

  /* The clock: one timer, running only while some chicklet is counting.
     Elapsed time is measured, not assumed to be TICK, so a background timer the
     browser has throttled cannot make the corner live longer than it should.

     What holds it is read off the document afresh every tick, not tracked from
     events. Pressing × removes the chicklet under the pointer from the DOM and
     no pointerout is ever delivered for it, so a tracked "hovered" would stay
     true until the pointer crossed another one. `:hover` cannot go stale, and
     matches an ancestor of what is hovered, so it holds for the region though
     the region itself takes no pointer events. `:focus-visible` rather than
     `:focus-within`: a link or button that was clicked keeps focus, and after
     pressing a chicklet's key link `:focus-within` would hold the stack open
     until the operator clicked elsewhere. */
  const running = stack.some(counting);
  useEffect(() => {
    if (!running) return;

    let last = performance.now();
    const tick = () => {
      const now = performance.now();
      const elapsed = now - last;
      last = now;

      const hold = clockHeld({
        hovered: region.current?.matches(':hover') ?? false,
        focused: region.current?.querySelector(':focus-visible') != null,
        hidden: document.visibilityState === 'hidden',
        dialog: document.querySelector('[aria-modal="true"]') !== null,
      });
      if (!hold) change((prev) => age(prev, elapsed));
    };
    // A hidden tab's timer is throttled to a tick a second or a minute, so the
    // first tick after it is shown would spend the time it was hidden.
    const shown = () => {
      last = performance.now();
    };

    const timer = window.setInterval(tick, TICK_MS);
    document.addEventListener('visibilitychange', shown);
    return () => {
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', shown);
    };
  }, [running, change]);

  // Monotonic and never reused, so React's key is stable and closing one
  // chicklet can never take a later one filed under the same issue key.
  const nextId = useRef(0);
  const listeners = useRef(new Set<() => void>());

  const confirm = useCallback<IssueConfirmations['confirm']>(
    (issue) => {
      nextId.current += 1;
      const id = nextId.current;
      const lifetime = readLifetime();
      change((prev) => raise(prev, issue, id, lifetime));
    },
    [change],
  );

  const moved = useCallback<IssueConfirmations['moved']>(
    (move) => {
      nextId.current += 1;
      const id = nextId.current;
      const lifetime = readLifetime();
      change((prev) => raiseMove(prev, move, id, lifetime));
    },
    [change],
  );

  const parked = useCallback<IssueConfirmations['parked']>(
    (park) => {
      nextId.current += 1;
      const id = nextId.current;
      const lifetime = readLifetime();
      change((prev) => raisePark(prev, park, id, lifetime));
    },
    [change],
  );

  const remanded = useCallback<IssueConfirmations['remanded']>(
    (remand) => {
      nextId.current += 1;
      const id = nextId.current;
      const lifetime = readLifetime();
      change((prev) => raiseRemand(prev, remand, id, lifetime));
    },
    [change],
  );

  const split = useCallback<IssueConfirmations['split']>(
    (made) => {
      nextId.current += 1;
      const id = nextId.current;
      const lifetime = readLifetime();
      change((prev) => raiseSplit(prev, made, id, lifetime));
    },
    [change],
  );

  const cascaded = useCallback<IssueConfirmations['cascaded']>(
    (issueKey, entries) => change((prev) => withCascade(prev, issueKey, entries)),
    [change],
  );

  const undo = useCallback<IssueConfirmations['undo']>(
    (id) => {
      const target = held.current.find((c) => c.id === id);
      // Also what makes a second press while one is in flight do nothing.
      if (!target || !canUndo(target)) return;

      change((prev) => settle(prev, id, 'undoing', null));

      // A 409 is the server saying the card is not as this chicklet left it -
      // somebody changed it since. That is final, and the sentence says what it
      // holds now. Anything else is a failure that may pass: the button stays so
      // it can be pressed again.
      const refuse = (err: unknown) => {
        const refused = err instanceof HttpError && err.status === 409;
        change((prev) => settle(prev, id, refused ? 'refused' : 'failed', message(err)));
      };

      void (async () => {
        if (target.kind === 'parked') {
          try {
            const issue = await setPriority(target.issueKey, target.restore, 'paused');
            // Its project or an ancestor may still pause it.
            const note = issue.parked ? 'priority put back, still parked' : 'no longer parked';
            change((prev) => settle(prev, id, 'undone', note));
            listeners.current.forEach((listener) => listener());
          } catch (err) {
            refuse(err);
          }
          return;
        }

        try {
          // The card first, and alone gating the rest: if it is not where this
          // chicklet left it, nothing under it is touched either.
          await moveIssue(target.issueKey, target.restore);

          // Then what the close offer took with it, one request at a time and
          // top-down - see cascadeOrder. Each is checked against the column the
          // offer put it in, so one that has moved since stays where it is and
          // is named, and the others still go back.
          const stayed: string[] = [];
          for (const entry of cascadeOrder(target.cascade)) {
            try {
              await moveIssue(entry.key, entry.restore);
            } catch (err) {
              stayed.push(err instanceof HttpError && err.status === 409 ? message(err) : `${entry.key} - ${message(err)}`);
            }
          }

          change((prev) => settle(prev, id, 'undone', undoneNote(target, stayed)));
          listeners.current.forEach((listener) => listener());
        } catch (err) {
          refuse(err);
        }
      })();
    },
    [change],
  );

  const undoNewest = useCallback(() => {
    const newest = newestUndoable(held.current);
    if (!newest) return false;
    undo(newest.id);
    return true;
  }, [undo]);

  const onUndone = useCallback<IssueConfirmations['onUndone']>((listener) => {
    listeners.current.add(listener);
    return () => void listeners.current.delete(listener);
  }, []);

  // Steady across renders, so a surface holding any of these in a dependency
  // list is not re-running on every keystroke elsewhere.
  const value = useMemo(
    () => ({ confirm, moved, parked, remanded, split, cascaded, undo, undoNewest, onUndone }),
    [confirm, moved, parked, remanded, split, cascaded, undo, undoNewest, onUndone],
  );

  return (
    <IssueConfirmationsContext.Provider value={value}>
      {children}
      <ConfirmationStack
        regionRef={region}
        stack={stack}
        onUndo={undo}
        onDismiss={(id) => change((prev) => dismiss(prev, id))}
        onDismissAll={() => change(() => [])}
      />
    </IssueConfirmationsContext.Provider>
  );
}

/**
 * The bottom-left corner.
 *
 * Drawn whether or not there is anything in it: a live region has to be in the
 * document *before* its content changes for a screen reader to announce the
 * change, so a region that appeared along with the first chicklet would
 * announce nothing. Empty it draws no box and takes no clicks.
 */
export function ConfirmationStack({
  regionRef,
  stack,
  onUndo,
  onDismiss,
  onDismissAll,
}: {
  regionRef?: Ref<HTMLDivElement>;
  stack: Confirmation[];
  onUndo: (id: number) => void;
  onDismiss: (id: number) => void;
  onDismissAll: () => void;
}) {
  return (
    <div
      ref={regionRef}
      className="hatch-confirmations"
      role="status"
      aria-live="polite"
      aria-label="Issues filed and moved"
    >
      {/* Only worth drawing where there is more than one to dismiss: with one
          chicklet its own close control is already the whole of the job. */}
      {stack.length > 1 && (
        <button type="button" className="hatch-confirmations-clear" onClick={onDismissAll}>
          Dismiss all
        </button>
      )}

      <ul className="hatch-confirmations-list">
        {stack.map((c) => (
          <Chicklet key={c.id} c={c} onDismiss={onDismiss}>
            {c.kind === 'moved' && <MoveLine c={c} onUndo={onUndo} />}
            {c.kind === 'parked' && <ParkLine c={c} onUndo={onUndo} />}
            {c.kind === 'remanded' && <RemandLine c={c} />}
            {c.kind === 'split' && <SplitLine c={c} />}
          </Chicklet>
        ))}
      </ul>
    </div>
  );
}

/**
 * The frame every chicklet is drawn in: the key link, a body holding the title
 * and then whatever `children` say, and the ×.
 *
 * The one frame there is. Its width is not its own - the list gives every
 * chicklet in it the same one, and lib/confirmationsCss.test.ts holds the
 * frame to declaring none - so a new kind of chicklet is a new body passed in
 * as `children`, never a new frame.
 */
export function Chicklet({
  c,
  onDismiss,
  children,
}: {
  c: Confirmation;
  onDismiss: (id: number) => void;
  children?: ReactNode;
}) {
  const standalone = useStandalone();
  const { keys } = useScope();

  return (
    <li className="hatch-confirmation">
      {/* A <Link> in the installed app: there is no second document to open
          there, so this is the only way to the issue, routed in place.
          Otherwise an anchor - target="_blank" opens a second document,
          which React Router does not route. appHref is what keeps that
          second document on the right prefix - this bundle answers at two
          addresses and only one of them names it. See lib/basename.ts. */}
      {standalone ? (
        <Link to={`/issues/${c.issueKey}`} className="hatch-confirmation-key">
          {c.issueKey}
        </Link>
      ) : (
        <a className="hatch-confirmation-key" href={appHref(scopedPath(`/issues/${c.issueKey}`, keys))} target="_blank" rel="noreferrer">
          {c.issueKey} ↗
        </a>
      )}
      <span className="hatch-confirmation-body">
        <span className="hatch-confirmation-title">{c.title}</span>
        {children}
      </span>
      {/* Named after what it closes, because "Dismiss" eight times over tells a
          screen reader nothing about which one is which. */}
      <button
        type="button"
        className="hatch-confirmation-close"
        aria-label={`Dismiss ${c.issueKey}`}
        title={`Dismiss ${c.issueKey}`}
        onClick={() => onDismiss(c.id)}
      >
        ×
      </button>
    </li>
  );
}

/**
 * What a move chicklet says under the title: the move, until it has been taken
 * back or has failed to be, and then the sentence that says which.
 */
function MoveLine({ c, onUndo }: { c: MovedConfirmation; onUndo: (id: number) => void }) {
  return <UndoLine c={c} said={`${c.from.name} → ${c.to.name}${cascadeClause(c)}`} onUndo={onUndo} />;
}

/** The same for a parking: `AER-12 parked`, until it has settled. */
function ParkLine({ c, onUndo }: { c: ParkedConfirmation; onUndo: (id: number) => void }) {
  return <UndoLine c={c} said={`${c.issueKey} parked`} onUndo={onUndo} />;
}

/**
 * The line, and the Undo on it.
 *
 * The tooltip names the shortcut for the operator's platform, and
 * `aria-keyshortcuts` names both, because the board answers either modifier.
 * Only a failed undo keeps the button: the other endings are final.
 */
function UndoLine({
  c,
  said,
  onUndo,
}: {
  c: MovedConfirmation | ParkedConfirmation;
  said: string;
  onUndo: (id: number) => void;
}) {
  const settled = c.note !== null && c.state !== 'undoing';
  const undoing = c.state === 'undoing';

  return (
    <span className="hatch-confirmation-move">
      <span className={c.state === 'moved' || undoing ? undefined : 'hatch-confirmation-note'}>
        {settled ? c.note : said}
      </span>
      {(c.state === 'moved' || c.state === 'failed' || undoing) && (
        <button
          type="button"
          className="hatch-confirmation-undo"
          disabled={undoing}
          aria-busy={undoing}
          aria-keyshortcuts="Meta+Z Control+Z"
          title={`Undo (${undoShortcutLabel(currentPlatform())})`}
          onClick={() => onUndo(c.id)}
        >
          {undoing ? 'Undoing…' : 'Undo'}
        </button>
      )}
    </span>
  );
}

/**
 * What a remand chicklet says under the title: what happened, and the way to
 * the dream. No Undo - a remand has none - so the line is a sentence and a
 * link and nothing to press but the link.
 *
 * The link is routed the way the key link above is: in place in the installed
 * app, else an anchor in a new tab on the prefix this bundle answers at.
 */
function RemandLine({ c }: { c: RemandedConfirmation }) {
  const standalone = useStandalone();
  const { keys } = useScope();

  return (
    <span className="hatch-confirmation-move">
      <span className="hatch-confirmation-note">{c.note}</span>
      {standalone ? (
        <Link to={c.dreamHref}>See the dream</Link>
      ) : (
        <a href={appHref(scopedDreamHref(c.dreamHref, keys))} target="_blank" rel="noreferrer">
          See the dream ↗
        </a>
      )}
    </span>
  );
}

/**
 * What a split chicklet says under the title: what happened, and the way to
 * the epic the work moved to. No Undo, so the line is a sentence and a link.
 * Routed as the remand's link is.
 */
function SplitLine({ c }: { c: SplitConfirmation }) {
  const standalone = useStandalone();
  const { keys } = useScope();

  return (
    <span className="hatch-confirmation-move">
      <span className="hatch-confirmation-note">{c.note}</span>
      {standalone ? (
        <Link to={`/issues/${c.issueKey}`}>See {c.issueKey}</Link>
      ) : (
        <a href={appHref(scopedPath(`/issues/${c.issueKey}`, keys))} target="_blank" rel="noreferrer">
          See {c.issueKey} ↗
        </a>
      )}
    </span>
  );
}
