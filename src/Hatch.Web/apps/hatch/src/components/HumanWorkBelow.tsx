import { Link } from 'react-router-dom';
import { humanWorkValue } from '../lib/humanWork';
import type { IssueCard } from '../types';

/** The most rows the list draws; any more fold into one "and N more" line. */
export const HUMAN_WORK_BELOW_LIMIT = 5;

/**
 * The ready human work beneath a card, as the first thing its peek shows.
 *
 * One row per card - the ◆ mark, the key as a link, the title - and past
 * `HUMAN_WORK_BELOW_LIMIT` a last line that links to `moreTo`, the peeked
 * card's own page, where the whole subtree is. The heading and the glyph carry
 * the meaning, so it does not rest on the purple alone. Draws nothing for an
 * empty list. `onFollow` is the peek closing, as the parent link beside it does.
 */
export function HumanWorkBelow({
  cards,
  moreTo,
  onFollow,
}: {
  cards: IssueCard[];
  moreTo: string;
  onFollow?: () => void;
}) {
  if (cards.length === 0) return null;
  const more = cards.length - HUMAN_WORK_BELOW_LIMIT;
  return (
    <section className="hatch-humanbelow" aria-label="Human work ready below">
      <h3 className="hatch-humanbelow-heading">Human work ready below</h3>
      <ul className="hatch-humanbelow-list">
        {cards.slice(0, HUMAN_WORK_BELOW_LIMIT).map((c) => (
          <li key={c.key} className="hatch-humanbelow-row">
            <span aria-hidden="true">{humanWorkValue('human').glyph}</span>
            <Link to={`/issues/${c.key}`} onClick={onFollow}>
              {c.key}
            </Link>
            <span className="hatch-humanbelow-title">{c.title}</span>
          </li>
        ))}
        {more > 0 && (
          <li className="hatch-humanbelow-row">
            <Link to={moreTo} onClick={onFollow}>
              and {more} more
            </Link>
          </li>
        )}
      </ul>
    </section>
  );
}
