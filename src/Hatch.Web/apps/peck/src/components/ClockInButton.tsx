import { useState } from 'react';
import { keep } from '../keep';
import type { WorkOutcome } from '../keep/workSession';
import { outcomeSentence } from '../lib/clockWords';
import { useWorkSession } from '../lib/useWorkSession';

/**
 * **Clock in**, for where the person is not clocked in: one press starts a session now. It draws nothing while
 * one runs, and with no signal it says it needs some and does nothing else.
 */
export function ClockInButton({ className = '' }: { className?: string }) {
  const { ready, session } = useWorkSession();
  const [view, setView] = useState<{ sentence: string | null; busy: boolean }>({ sentence: null, busy: false });
  if (!ready || session) return null;

  async function press() {
    setView({ sentence: null, busy: true });
    const outcome = await keep.clockIn().catch((): WorkOutcome => ({ kind: 'failed' }));
    setView({ sentence: outcomeSentence('in', outcome), busy: false });
  }

  return (
    <div className={`peck-clock-in ${className}`.trim()}>
      <button type="button" className="peck-button peck-clock-in-button" disabled={view.busy} onClick={() => void press()}>
        Clock in
      </button>
      {view.sentence !== null && (
        <p role="alert" className="peck-clock-in-sentence">
          {view.sentence}
        </p>
      )}
    </div>
  );
}
