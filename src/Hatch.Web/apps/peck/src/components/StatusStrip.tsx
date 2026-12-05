import { Fragment, useEffect, useRef, useState, type ReactNode } from 'react';
// The subpath, never the `@hatch/ui` barrel: that one brings the board's components.
import { signInHref } from '@hatch/ui/signIn';
import { keep } from '../keep';
import { describeAside, describeChange, type Titles } from '../lib/describeChange';
import { formatTime } from '../lib/formatTime';
import { takeOpening } from '../lib/opensOnStart';
import { CLEAR, type Standing } from '../lib/standing';
import { NO_DETAIL, sheetTitle, stateSentence, stripWords, type StripDetail } from '../lib/stripWords';
import { useStanding } from '../lib/useStanding';
import { Sheet } from './Sheet';

/** Counts and times in the label face; everything else in the page's own. */
function counted(text: string): ReactNode {
  return text.split(/(\d+(?::\d+)?)/).map((part, at) =>
    at % 2 === 1 ? (
      <span key={at} className="peck-count">
        {part}
      </span>
    ) : (
      <Fragment key={at}>{part}</Fragment>
    ),
  );
}

/** The strip itself: the whole of it is one button. Nothing where there is nothing to say. */
export function Strip({ standing, onOpen }: { standing: Standing; onOpen?: () => void }) {
  if (standing.kind === 'clear') return null;

  const { message, count } = stripWords(standing);
  const filled = standing.kind === 'sending' && standing.of > 0 ? Math.min(100, Math.round((standing.sent / standing.of) * 100)) : 0;

  return (
    <button type="button" className={`peck-strip peck-strip--${standing.kind}`} aria-haspopup="dialog" onClick={onOpen}>
      <span className="peck-strip-message">{message}</span>
      {count !== null && <span className="peck-strip-count peck-count">{count}</span>}
      {standing.kind === 'sending' && (
        <span className="peck-strip-rule" aria-hidden="true">
          <span className="peck-strip-fill" style={{ width: `${filled}%` }} />
        </span>
      )}
    </button>
  );
}

function Point({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="peck-sheet-point">
      <h3>{title}</h3>
      <p>{children}</p>
    </section>
  );
}

export function NoSignalBody({ copyTime }: { copyTime: string | null }) {
  const others = 'Others’ changes and moved tickets show when you land.';
  return (
    <>
      <Point title="Filing tickets">{'"Hatch it" is saved, and the ticket is filed when you land.'}</Point>
      <Point title="Your agent">It runs on your runner, so asking it waits too.</Point>
      <Point title="News from others">{counted(copyTime ? `${others} Your copy is from ${copyTime}.` : others)}</Point>
      <p>Everything else works here, and each change keeps the time it was made.</p>
    </>
  );
}

/** The sign-in ran out: nothing is lost, and signing in is what sends it. */
export function SignedOutBody({ waiting, onLater }: { waiting: number; onLater?: () => void }) {
  return (
    <>
      <p>Your Hatch sign-in ran out while you were away.</p>
      <p>{waiting > 0 ? 'Nothing is lost. The changes stay on this phone until you sign in.' : 'Nothing is lost. Sign in to catch up on what others changed.'}</p>
      <div className="peck-sheet-actions">
        <a className="peck-button" href={signInHref()}>
          Sign in
        </a>
        <button type="button" className="peck-button peck-button--quiet" onClick={onLater}>
          Later
        </button>
      </div>
    </>
  );
}

export function SendingBody({ standing, detail }: { standing: Extract<Standing, { kind: 'sending' }>; detail: StripDetail }) {
  return (
    <>
      <ol className="peck-sheet-lines">
        {detail.queue.map((line, at) => (
          <li key={at}>{counted(line)}</li>
        ))}
      </ol>
      <p>then Peck catches up on what others changed</p>
      <p>{counted(`${standing.sent} of ${standing.of} sent`)}</p>
      {detail.filed.length > 0 && (
        <ul className="peck-sheet-lines">
          {detail.filed.map((key) => (
            <li key={key}>Filed {key}</li>
          ))}
        </ul>
      )}
    </>
  );
}

/** A plain list of what Hatch held back; HA-3060 replaces it with the choosing. */
export function NeedsYouBody({ detail }: { detail: StripDetail }) {
  return (
    <ul className="peck-sheet-lines">
      {detail.aside.map((line, at) => (
        <li key={at}>{counted(line)}</li>
      ))}
    </ul>
  );
}

export function SheetBody({ standing, detail, onLater }: { standing: Standing; detail: StripDetail; onLater?: () => void }) {
  switch (standing.kind) {
    case 'clear':
      return null;
    case 'no-signal':
      return <NoSignalBody copyTime={detail.copyTime} />;
    case 'signed-out':
      return <SignedOutBody waiting={standing.waiting} onLater={onLater} />;
    case 'sending':
      return <SendingBody standing={standing} detail={detail} />;
    case 'needs-you':
      return <NeedsYouBody detail={detail} />;
  }
}

/**
 * Reads what the open sheet says: the queue, the changes held back, the tickets
 * filed and when the copy is from. Read when the sheet opens and again when the
 * standing moves under it; nothing is read while it is shut.
 */
function useStripDetail(open: boolean, standing: Standing): StripDetail {
  const [detail, setDetail] = useState<StripDetail>(NO_DETAIL);
  const moved = JSON.stringify(standing);

  useEffect(() => {
    if (!open) return;
    let live = true;
    void (async () => {
      try {
        const [changes, held, lists] = await Promise.all([keep.readChanges(), keep.readAside(), keep.shownLists()]);
        const titles: Titles = new Map(lists.flatMap((list) => [...list.full.open, ...list.full.closed].map((todo) => [todo.key, todo.title] as const)));
        const answered = lists.map((list) => list.answeredAt);
        if (!live) return;
        setDetail({
          queue: changes.map((change) => describeChange(change, titles)),
          aside: held.map((one) => describeAside(one, titles)),
          filed: keep.sendState().filed,
          // The oldest, since a copy is only as new as its oldest list.
          copyTime: answered.length > 0 ? formatTime(Math.min(...answered)) : null,
        });
      } catch {
        // The phone's own storage failing is HA-3061's to tell.
      }
    })();
    return () => {
      live = false;
    };
  }, [open, moved]);

  return detail;
}

/** Between the masthead and the page: says whether there is signal, what waits, and what needs the person. */
export function StatusStrip() {
  const standing = useStanding();
  const [open, setOpen] = useState(false);
  const clear = standing.kind === 'clear';

  // The sheet opens by itself when the signed-out state begins, once in a launch; after that, on a tap.
  const before = useRef<Standing>(CLEAR);
  useEffect(() => {
    if (takeOpening(before.current, standing)) setOpen(true);
    before.current = standing;
  }, [standing]);

  // A sheet that was open when the strip went does not come back when the strip does.
  if (clear && open) setOpen(false);

  const showing = open && !clear;
  const detail = useStripDetail(showing, standing);

  return (
    <>
      <p className="peck-sr-only" role="status" aria-live="polite">
        {stateSentence(standing)}
      </p>
      <Strip standing={standing} onOpen={() => setOpen(true)} />
      {showing && (
        <Sheet title={sheetTitle(standing)} onClose={() => setOpen(false)}>
          <SheetBody standing={standing} detail={detail} onLater={() => setOpen(false)} />
        </Sheet>
      )}
    </>
  );
}
