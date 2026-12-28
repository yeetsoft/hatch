import type { ReactNode } from 'react';
import type { IssueCard } from '../types';
import { IssueSection } from './IssueSection';

/**
 * A section of the issue page that is drawn from the cards under the issue -
 * every descendant at any depth - which the page reads apart from the issue
 * and which can answer long after it.
 *
 * - The cards are here: the section, as `children` draws it.
 * - They have not answered: the section's own heading with a line saying so,
 *   or nothing where `quiet` - a section that may well draw nothing once it
 *   can look must not flash a heading first.
 * - The read failed: the heading with the failure, in the section, so the
 *   rest of the page stays drawn.
 *
 * `when` is whether the section would draw at all: where it would not, this
 * draws nothing in any of the three.
 */
export function NeedsSubtree({
  cards,
  error,
  id,
  title,
  domId,
  className,
  quiet = false,
  when = true,
  children,
}: {
  cards: IssueCard[] | null;
  error: string | null;
  /** The section's storage key, as `IssueSection` takes it. */
  id: string;
  title: ReactNode;
  domId?: string;
  className?: string;
  quiet?: boolean;
  when?: boolean;
  children: (cards: IssueCard[]) => ReactNode;
}) {
  if (!when) return null;
  if (cards) return <>{children(cards)}</>;
  if (quiet && !error) return null;

  return (
    <IssueSection id={id} title={title} domId={domId} className={className}>
      {error ? (
        <p className="text-danger">Could not read what is under this issue: {error}</p>
      ) : (
        <p className="text-muted">Loading what is under this issue…</p>
      )}
    </IssueSection>
  );
}
