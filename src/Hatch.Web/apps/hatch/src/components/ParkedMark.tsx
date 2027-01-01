import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { parkedWords, stopAfter } from '../lib/parkedWords';
import type { IssueCard } from '../types';

/**
 * The first mark on a parked card: the pause glyph and a few words. The title
 * carries the whole sentence, and the tab stop lets focus show it as hover does.
 * Where a day to look again is set, a small calendar sits beside the pause glyph
 * and the title says the day. Nothing where the card is not parked.
 */
export function ParkedMark({ card }: { card: Pick<IssueCard, 'parked' | 'projectKey'> }) {
  const words = parkedWords(card);
  if (!words) return null;
  return (
    <span className="hatch-card-parked" title={words.hover} tabIndex={0}>
      <span aria-hidden="true">⏸</span>
      {words.lookAgain && (
        <span aria-hidden="true" className="hatch-card-look-again">
          🗓
        </span>
      )}{' '}
      {words.mark}
    </span>
  );
}

/** Today's date in UTC as `yyyy-MM-dd` - the server's own "today", and the earliest day it takes. */
const todayUtc = () => new Date().toISOString().slice(0, 10);

/**
 * One line under a title - why the ticket is parked, what it waits for, and what brings it back. Null where it
 * is not parked. The question links to the ticket it is asked on. `clamp` holds the question to one line, for
 * the peek; the issue page shows it whole.
 *
 * With `onLookAgain`, a ticket whose own pause waits for a question also draws a date and two buttons under the
 * line. The day is saved on a press of Set and never on change: a date typed by hand passes through values like
 * `0002` on its way to the year. A ticket parked by an epic or its project says the day and has no control, since
 * the day is set on the ticket that waits.
 */
export function ParkedLine({
  card,
  clamp = false,
  onLookAgain,
  busy = false,
}: {
  card: Pick<IssueCard, 'parked' | 'projectKey'>;
  clamp?: boolean;
  /** Saves the day, or clears it with null. Absent, the line draws no control. */
  onLookAgain?: (on: string | null) => void;
  busy?: boolean;
}) {
  const saved = card.parked?.lookAgainOn ?? '';
  // The draft follows the saved day when it moves under it - after a save, a clear, or another reader's change.
  const [draft, setDraft] = useState(saved);
  const [seen, setSeen] = useState(saved);
  if (seen !== saved) {
    setSeen(saved);
    setDraft(saved);
  }

  const words = parkedWords(card);
  if (!words) return null;

  const waits = words.waits;
  const control = onLookAgain && card.parked?.pause === 'own' && card.parked.waitsFor;
  return (
    <>
      <p className="hatch-parked-line">
        <span aria-hidden="true">⏸</span> {waits ? waits.lead : words.line}
        {waits && (
          <>
            {' '}
            {waits.label}
            {waits.body && (
              <>
                {' '}
                <span className={clamp ? 'hatch-parked-waits hatch-parked-waits-clamped' : 'hatch-parked-waits'}>
                  {waits.key ? <Link to={`/issues/${waits.key}`}>{waits.body}</Link> : waits.body}
                </span>
              </>
            )}
            {waits.answered && <> {waits.answered}</>}
            {words.lookAgain && (
              <>
                {waits.answered ? ' ' : stopAfter(waits.body ?? waits.label)}
                Look again on {words.lookAgain}.
              </>
            )}
          </>
        )}
      </p>
      {control && (
        <div className="hatch-look-again">
          <label className="hatch-look-again-field">
            <span>Look again on</span>
            <input type="date" min={todayUtc()} value={draft} onChange={(e) => setDraft(e.target.value)} />
          </label>
          <Button disabled={busy || !draft || draft === saved} onClick={() => onLookAgain(draft)}>
            Set
          </Button>
          {saved && (
            <Button
              disabled={busy}
              onClick={() => {
                setDraft('');
                onLookAgain(null);
              }}
            >
              Clear
            </Button>
          )}
        </div>
      )}
    </>
  );
}
