import type { ReactNode } from 'react';
import type { Board } from '../types';
import { IssueSection } from './IssueSection';

/**
 * A section of the issue page that is drawn from the board's cards, which the
 * page reads apart from the issue and which can answer long after it.
 *
 * - The board is here: the section, as `children` draws it.
 * - It has not answered: the section's own heading with a line saying so, or
 *   nothing where `quiet` - a section that may well draw nothing once it can
 *   look must not flash a heading first.
 * - Its read failed: the heading with the failure, in the section, so the rest
 *   of the page stays drawn.
 *
 * `when` is whether the section would draw at all: where it would not, this
 * draws nothing in any of the three.
 */
export function NeedsBoard({
  board,
  error,
  id,
  title,
  domId,
  className,
  quiet = false,
  when = true,
  children,
}: {
  board: Board | null;
  error: string | null;
  /** The section's storage key, as `IssueSection` takes it. */
  id: string;
  title: ReactNode;
  domId?: string;
  className?: string;
  quiet?: boolean;
  when?: boolean;
  children: (board: Board) => ReactNode;
}) {
  if (!when) return null;
  if (board) return <>{children(board)}</>;
  if (quiet && !error) return null;

  return (
    <IssueSection id={id} title={title} domId={domId} className={className}>
      {error ? (
        <p className="text-danger">Could not read the board: {error}</p>
      ) : (
        <p className="text-muted">Loading the board…</p>
      )}
    </IssueSection>
  );
}
