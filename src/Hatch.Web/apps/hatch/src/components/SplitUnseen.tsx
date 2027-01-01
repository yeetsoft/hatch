import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { leaveSplitParked } from '../api/client';
import { message } from '../lib/errors';
import type { BallotSplit } from '../types';

/**
 * What a card says of a split a session made: who parked what, and the press that
 * takes the card off the Ballot and leaves the pause and the question as they are.
 * One component for both Ballot views, so they cannot come to disagree.
 */
export function SplitUnseen({
  split,
  onDone,
  noPauseNote = false,
}: {
  split: BallotSplit;
  onDone: () => void;
  /** The card's other notes already say none of its presses lifts the pause. */
  noPauseNote?: boolean;
}) {
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function leave() {
    setSaving(true);
    setError(null);
    try {
      await leaveSplitParked(split.key);
      onDone();
    } catch (err) {
      setError(message(err));
    } finally {
      setSaving(false);
    }
  }

  return (
    <div className="hatch-ballot-card-decided hatch-ballot-split">
      {split.cut ? (
        <>
          <p>
            {split.by} split <Link to={`/issues/${split.key}`}>{split.key}</Link>: {split.cut.moved} of {split.cut.total} criteria
            set aside from <Link to={`/issues/${split.cut.key}`}>{split.cut.key}</Link>.
          </p>
          <blockquote className="hatch-ballot-split-why">{split.cut.standsAlone}</blockquote>
          <p>
            <Link to={`/issues/${split.cut.key}#comment-${split.cut.commentId}`}>See the comment</Link>
          </p>
        </>
      ) : (
        <p>
          {split.by} split <Link to={`/issues/${split.key}`}>{split.key}</Link> off{' '}
          {split.fromKey ? <Link to={`/issues/${split.fromKey}`}>{split.fromKey}</Link> : 'another ticket'} and set{' '}
          {split.setAside} {split.setAside === 1 ? 'ticket' : 'tickets'} aside.
        </p>
      )}
      {!noPauseNote && <p className="text-muted">Answering does not lift the pause, and neither does Leave it parked.</p>}
      <Button className="hatch-ballot-split-leave" loading={saving} onClick={() => void leave()}>
        Leave it parked
      </Button>
      {error && <p className="text-danger">{error}</p>}
    </div>
  );
}
