import { useState } from 'react';
import { Button } from '@hatch/ui';
import { addPitchVerdict } from '../api/client';
import { message } from '../lib/errors';
import { giveVerdict, REASON_MAX, yesWords } from '../lib/pitches';
import type { VerdictOutcome } from '../lib/pitches';
import type { PitchVerdict } from '../types';

/**
 * The reason box, the three calls, and the sentence on what a yes will do.
 *
 * Nothing is sent until a call is pressed, and the calls wait until the pitch
 * has said whether the caller may file it: `canFile` is null until then, and a
 * yes pressed blind would promise a thing this line has not said.
 */
export function PitchCalls({
  pitchId,
  canFile,
  hasLadder,
  onDone,
  send = addPitchVerdict,
}: {
  pitchId: number;
  /** Null while the pitch is still being read. */
  canFile: boolean | null;
  /** Whether the pitch's project has a ladder, so a yes makes an area. */
  hasLadder?: boolean | null;
  /** A call landed. The card shows what it left. */
  onDone: (outcome: VerdictOutcome, call: PitchVerdict['call']) => void;
  send?: typeof addPitchVerdict;
}) {
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState<PitchVerdict['call'] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const waiting = canFile === null;

  async function press(call: PitchVerdict['call']) {
    if (busy) return;
    setBusy(call);
    setError(null);
    try {
      const outcome = await giveVerdict(send, pitchId, call, reason);
      setReason('');
      onDone(outcome, call);
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(null);
    }
  }

  return (
    <div className="hatch-pitch-calls">
      <textarea
        className="hatch-pitch-reason"
        rows={2}
        maxLength={REASON_MAX}
        value={reason}
        aria-label="Reason"
        placeholder="A reason, if you want to give one."
        onChange={(e) => setReason(e.target.value)}
      />
      <p className="text-muted hatch-pitch-yes-words">{yesWords(canFile, hasLadder)}</p>
      <div className="hatch-pitch-buttons">
        <Button variant="primary" disabled={waiting || busy !== null} loading={busy === 'yes'} onClick={() => void press('yes')}>
          Yes
        </Button>
        <Button disabled={waiting || busy !== null} loading={busy === 'yes_design'} onClick={() => void press('yes_design')}>
          Yes, with design
        </Button>
        <Button disabled={waiting || busy !== null} loading={busy === 'no'} onClick={() => void press('no')}>
          No
        </Button>
      </div>
      {error && <p className="text-danger">{error}</p>}
    </div>
  );
}
