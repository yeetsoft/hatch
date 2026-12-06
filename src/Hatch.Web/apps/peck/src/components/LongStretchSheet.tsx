import { useState } from 'react';
import type { Answer, OwedShown } from '../keep';
import { counted } from '../keep/stretch';
import { formatDate } from '../lib/formatDate';
import { formatTime } from '../lib/formatTime';
import { timeWords } from '../lib/timeWords';
import { Sheet } from './Sheet';

/** `at` read as a clock time, with the day added where it falls on a different one than `now`. */
function whenWords(at: number, now: number, zone?: string): string {
  const day = formatDate(new Date(at).toISOString(), zone);
  return day === formatDate(new Date(now).toISOString(), zone) ? formatTime(at, zone) : `${formatTime(at, zone)}, ${day}`;
}

export type LongStretchBodyProps = {
  owed: OwedShown;
  now: number;
  zone?: string;
  onAnswer: (answer: Answer) => void;
};

/**
 * What the sheet holds: how long the stretch ran, then three answers. All of
 * it and None of it answer at once; It ended earlier opens a range from the
 * stretch's start to its end, in one-minute steps, starting at the last moment
 * the person did something, with the chosen time and what it counts beside it.
 * A range, never a field: it cannot pass the end, and takes no typed hours.
 * Pure, given what `LongStretchSheet` holds.
 */
export function LongStretchBody({ owed, now, zone, onAnswer }: LongStretchBodyProps) {
  const [choosing, setChoosing] = useState(false);
  const [at, setAt] = useState(owed.lastActiveAt);

  return (
    <>
      <p>{`“${owed.title}” ran ${timeWords(owed.ranSeconds)}. Did all of it count?`}</p>
      {!choosing ? (
        <div className="peck-sheet-actions">
          <button type="button" className="peck-button" onClick={() => onAnswer({ kind: 'all' })}>
            All of it
          </button>
          <button type="button" className="peck-sheet-choice" onClick={() => setChoosing(true)}>
            It ended earlier
          </button>
          <button type="button" className="peck-sheet-choice" onClick={() => onAnswer({ kind: 'none' })}>
            None of it
          </button>
        </div>
      ) : (
        <div className="peck-owed-range">
          <input
            type="range"
            className="peck-owed-slider"
            aria-label="When it ended"
            min={owed.startedAt}
            max={owed.endedAt}
            step={60_000}
            value={at}
            onChange={(event) => setAt(Number(event.target.value))}
          />
          <p className="peck-owed-chosen">{`${whenWords(at, now, zone)} · ${timeWords(counted(owed, { kind: 'until', at }))} counted`}</p>
          <button type="button" className="peck-button" onClick={() => onAnswer({ kind: 'until', at })}>
            That’s when it ended
          </button>
        </div>
      )}
    </>
  );
}

/**
 * The sheet a stretch that ran long opens with, once it ends: required, so
 * nothing but an answer takes it down. Mounted from `useOwed()` in `App`, on
 * every route, so it shows again at launch until it is answered.
 */
export function LongStretchSheet({ owed, now = () => Date.now(), onAnswer }: { owed: OwedShown; now?: () => number; onAnswer: (answer: Answer) => void }) {
  return (
    <Sheet title="That ran a while" onClose={() => {}} required>
      <LongStretchBody owed={owed} now={now()} onAnswer={onAnswer} />
    </Sheet>
  );
}
