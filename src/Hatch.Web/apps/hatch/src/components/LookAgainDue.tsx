import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { leaveSplitParked, setLookAgain } from '../api/client';
import { message } from '../lib/errors';
import { day } from '../lib/splitLineage';
import type { BallotLookAgain } from '../types';

const DAY = 86_400_000;

/** Tomorrow in UTC, as a date input reads it: a day to look again that is today would leave the card where it is. */
const tomorrowUtc = (now: Date): string => new Date(now.getTime() + DAY).toISOString().slice(0, 10);

/** Whole days since it was parked: `40 days`, `1 day`, `less than a day`. */
export function parkedFor(since: string, now: Date): string {
  const days = Math.floor(Math.max(0, now.getTime() - Date.parse(since)) / DAY);
  if (Number.isNaN(days) || days === 0) return 'less than a day';
  return days === 1 ? '1 day' : `${days} days`;
}

/**
 * What a card says on the day a person chose to look at parked work again, with
 * **Later** and **Give up**. Answering is the card's own. One component for both
 * Ballot views, so they cannot come to disagree.
 */
export function LookAgainDue({
  lookAgain,
  splitKey,
  onGiveUp,
  onDone,
}: {
  lookAgain: BallotLookAgain;
  /** Set where the card is also a split nobody has seen: Later ends that too, so the card leaves. */
  splitKey?: string;
  /** Absent where the board has no deferred column to shelve into. */
  onGiveUp?: (key: string) => void;
  onDone: () => void;
}) {
  const [draft, setDraft] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const now = new Date();
  const min = tomorrowUtc(now);

  async function later() {
    setSaving(true);
    setError(null);
    try {
      await setLookAgain(lookAgain.key, draft);
      if (splitKey) await leaveSplitParked(splitKey);
      onDone();
    } catch (err) {
      setError(message(err));
    } finally {
      setSaving(false);
    }
  }

  const under = lookAgain.under;
  return (
    <div className="hatch-ballot-card-decided hatch-ballot-look-again">
      <p>
        You asked to see this again on {day(lookAgain.on)}. Parked {parkedFor(lookAgain.parkedSince, now)}.
      </p>
      <p>
        <Link to={`/issues/${lookAgain.key}`}>{lookAgain.key}</Link> is parked, with{' '}
        {under === 0 ? (
          'no ticket'
        ) : (
          <Link to={`/issues/${lookAgain.key}#progress`}>
            {under} {under === 1 ? 'ticket' : 'tickets'}
          </Link>
        )}{' '}
        under it.
      </p>
      <div className="hatch-look-again">
        <label className="hatch-look-again-field">
          <span>Look again on</span>
          <input type="date" min={min} value={draft} onChange={(e) => setDraft(e.target.value)} />
        </label>
        <Button loading={saving} disabled={!draft || draft < min} onClick={() => void later()}>
          Later
        </Button>
        {onGiveUp && <Button onClick={() => onGiveUp(lookAgain.key)}>Give up</Button>}
      </div>
      <p className="text-muted">None of these lifts the pause.</p>
      {error && <p className="text-danger">{error}</p>}
    </div>
  );
}
