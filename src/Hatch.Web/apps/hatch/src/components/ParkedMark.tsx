import { Link } from 'react-router-dom';
import { parkedWords } from '../lib/parkedWords';
import type { IssueCard } from '../types';

/**
 * The first mark on a parked card: the pause glyph and a few words. The title
 * carries the whole sentence, and the tab stop lets focus show it as hover does.
 * Nothing where the card is not parked.
 */
export function ParkedMark({ card }: { card: Pick<IssueCard, 'parked' | 'projectKey'> }) {
  const words = parkedWords(card);
  if (!words) return null;
  return (
    <span className="hatch-card-parked" title={words.hover} tabIndex={0}>
      <span aria-hidden="true">⏸</span> {words.mark}
    </span>
  );
}

/**
 * One line under a title - why the ticket is parked, what it waits for, and what brings it back. Null where it
 * is not parked. The question links to the ticket it is asked on. `clamp` holds the question to one line, for
 * the peek; the issue page shows it whole.
 */
export function ParkedLine({ card, clamp = false }: { card: Pick<IssueCard, 'parked' | 'projectKey'>; clamp?: boolean }) {
  const words = parkedWords(card);
  if (!words) return null;

  const waits = words.waits;
  return (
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
        </>
      )}
    </p>
  );
}
