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

/** One line under a title - why the ticket is parked, and what brings it back. Null where it is not. */
export function ParkedLine({ card }: { card: Pick<IssueCard, 'parked' | 'projectKey'> }) {
  const words = parkedWords(card);
  if (!words) return null;
  return (
    <p className="hatch-parked-line">
      <span aria-hidden="true">⏸</span> {words.line}
    </p>
  );
}
