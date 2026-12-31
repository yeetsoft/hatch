import { Link } from 'react-router-dom';
import { splitLines } from '../lib/splitLineage';
import type { SplitLineage } from '../types';

/**
 * One line for each split this ticket was part of, with the other half linked. It comes from history, so it
 * is drawn whether or not the ticket is still parked, and after it closes. Nothing where it was never split.
 */
export function SplitLineageLines({ lineage }: { lineage?: readonly SplitLineage[] | null }) {
  const lines = splitLines(lineage);
  if (lines.length === 0) return null;

  return (
    <div className="hatch-split-lineage-lines">
      {lines.map((line, i) => (
        <p key={i} className="hatch-split-lineage">
          {line.before}
          {line.key && <Link to={`/issues/${line.key}`}>{line.key}</Link>}
          {line.after}
        </p>
      ))}
    </div>
  );
}
