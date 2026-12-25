import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { changesOf } from '../lib/ladderScreen';
import type { LadderProposal } from '../types';

interface Props {
  proposal: LadderProposal;
  canEdit: boolean;
  /** The proposal being decided now, or null. */
  deciding: number | null;
  /** What the last decision on it was refused with. */
  refusal: string[] | undefined;
  onApprove: () => void;
  onReject: () => void;
}

/**
 * One change a session has proposed to a project's ladder: who, when, which ticket and why, what it would
 * change, and the ladder it would write. An owner approves or rejects it; one that has gone out of date can
 * only be rejected.
 */
export function LadderProposalCard({ proposal: p, canEdit, deciding, refusal, onApprove, onReject }: Props) {
  const changes = changesOf(p);
  return (
    <li className="hatch-ladder-proposal">
      <p>
        <strong>{p.author}</strong> proposed this on {new Date(p.createdAt).toLocaleDateString()}
        {p.issueKey && (
          <>
            {' '}
            for{' '}
            <Link className="hatch-ladder-link" to={`/issues/${p.issueKey}`} target="_blank" rel="noreferrer">
              {p.issueKey}
            </Link>
          </>
        )}
        .
      </p>
      <p>{p.reason}</p>
      {changes.length > 0 ? (
        <ul className="hatch-ladder-changes">
          {changes.map((line, i) => (
            <li key={i}>{line}</li>
          ))}
        </ul>
      ) : (
        <p className="text-muted">It changes nothing this screen lists.</p>
      )}
      <details>
        <summary>The proposed ladder</summary>
        <pre className="hatch-ladder-yaml">{p.proposedYaml}</pre>
      </details>
      {p.outOfDate && (
        <p className="text-muted">The ladder has changed since this was proposed, so it cannot be approved.</p>
      )}
      {canEdit && (
        <div className="hatch-form-actions">
          {!p.outOfDate && (
            <Button variant="primary" loading={deciding === p.id} disabled={deciding !== null} onClick={onApprove}>
              Approve
            </Button>
          )}
          <Button disabled={deciding !== null} onClick={onReject}>
            Reject
          </Button>
        </div>
      )}
      {refusal && (
        <ul className="hatch-ladder-faults text-danger" role="alert">
          {refusal.map((line, i) => (
            <li key={i}>{line}</li>
          ))}
        </ul>
      )}
    </li>
  );
}
