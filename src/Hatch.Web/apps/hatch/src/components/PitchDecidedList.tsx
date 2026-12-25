import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { getPitch, getPitches } from '../api/client';
import { PitchCalls } from './PitchCalls';
import { PitchAgentsLine, PitchLinks, PitchSource, PitchVerdicts } from './PitchCard';
import { message } from '../lib/errors';
import { afterWords, agentsWords, appendDecided, areaPath, askedWords, decidedRequest, turnedDownReason } from '../lib/pitches';
import type { VerdictOutcome } from '../lib/pitches';
import type { Pitch } from '../types';

/**
 * The pitches already decided, the newest decision first, a page at a time.
 *
 * The list route cannot ask for both decided states at once, so this reads the
 * whole list past the waiting ones: `waitingTotal` is where the decided begin.
 */
export function PitchDecidedList({ ids, waitingTotal, onDecided }: {
  ids: number[];
  waitingTotal: number;
  /** A turned-down pitch was changed: the page reads its counts again. */
  onDecided: (outcome: VerdictOutcome) => void;
}) {
  const [rows, setRows] = useState<Pitch[]>([]);
  const [total, setTotal] = useState<number | null>(null);
  const [offset, setOffset] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const read = useCallback(
    async (from: number) => {
      try {
        const page = await getPitches(decidedRequest(ids, waitingTotal, from));
        setError(null);
        setRows((held) => (from === 0 ? appendDecided([], page.pitches) : appendDecided(held, page.pitches)));
        setTotal(page.total);
        setOffset(from + page.pitches.length);
      } catch (err) {
        setError(message(err));
      } finally {
        setLoading(false);
      }
    },
    [ids, waitingTotal],
  );

  useEffect(() => {
    void read(0);
  }, [read]);

  if (error && rows.length === 0) return <p className="text-danger">{error}</p>;
  if (total === null) return <p className="text-muted">Loading…</p>;
  if (rows.length === 0) return <p className="hatch-attention-empty">No pitch has been decided yet.</p>;

  return (
    <div className="hatch-pitch-decided">
      <ul className="hatch-pitch-decided-list">
        {rows.map((row) => (
          <li key={row.id}>
            <PitchDecidedRow pitch={row} onDecided={onDecided} />
          </li>
        ))}
      </ul>
      {error && <p className="text-danger">{error}</p>}
      {offset < total - waitingTotal && (
        <Button
          loading={loading}
          onClick={() => {
            setLoading(true);
            void read(offset);
          }}
        >
          Show more
        </Button>
      )}
    </div>
  );
}

/** One decided pitch. A filed one links to its area or its epic; a turned-down one shows
    why, and keeps its calls so a person may change their mind. The agents' line
    opens the verdicts; a turned-down row's start open, since it reads them
    already, and any other starts closed. */
export function PitchDecidedRow({ pitch, onDecided }: { pitch: Pitch; onDecided: (outcome: VerdictOutcome) => void }) {
  const [now, setNow] = useState<Pitch>(pitch);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [open, setOpen] = useState(pitch.state === 'turned_down');

  const down = now.state === 'turned_down';
  // The list leaves out the verdicts; a turned-down row reads its own.
  useEffect(() => {
    if (pitch.state !== 'turned_down') return;
    let live = true;
    getPitch(pitch.id).then(
      (read) => live && setNow(read),
      (err) => live && setError(message(err)),
    );
    return () => {
      live = false;
    };
  }, [pitch.id, pitch.state]);

  const reason = turnedDownReason(now.verdicts);
  const asked = askedWords(now.asked);
  const hasLine = agentsWords(now.agents) !== null;

  // The list leaves out the verdicts: a press on a row that has none reads them first, then opens.
  const toggle = async () => {
    if (open) return setOpen(false);
    if (now.verdicts === null) {
      try {
        setNow(await getPitch(now.id));
        setError(null);
      } catch (err) {
        setError(message(err));
        return;
      }
    }
    setOpen(true);
  };

  return (
    <article className="hatch-pitch-row" aria-label={now.title}>
      <div className="hatch-pitch-row-head">
        <span className="hatch-pitch-row-key">{now.projectKey}</span>
        <strong className="hatch-pitch-row-title">{now.title}</strong>
      </div>
      <p className="text-muted hatch-pitch-source">
        <PitchSource pitch={now} /> · {new Date(now.updatedAt).toLocaleDateString()}
        {asked && <> · {asked}</>}
      </p>
      {now.state === 'filed' && now.area ? (
        <p>
          Filed as area <Link to={areaPath(now.area.id)}>{now.area.name}</Link>
        </p>
      ) : (
        now.state === 'filed' &&
        now.issueKey && (
          <p>
            Filed as <Link to={`/issues/${now.issueKey}`}>{now.issueKey}</Link>
          </p>
        )
      )}
      <PitchLinks pitch={now} />
      {now.state === 'waiting' && <p className="hatch-pitch-note">Waiting again, on the Pitches page's queue.</p>}
      {down && <p className="hatch-pitch-reason-shown">{reason ? `Turned down: ${reason}` : 'Turned down, with no reason given.'}</p>}
      <PitchAgentsLine agents={now.agents} open={open} onToggle={() => void toggle()} />
      {(open || (down && !hasLine)) && <PitchVerdicts verdicts={now.verdicts} />}
      {error && <p className="text-danger">{error}</p>}
      {down && (
        <>
          {note && <p className="hatch-pitch-note">{note}</p>}
          <PitchCalls
            pitchId={now.id}
            canFile={now.canFile}
            hasLadder={now.hasLadder}
            onDone={(outcome, call) => {
              setNow(outcome.pitch);
              setNote(afterWords(call, outcome.pitch.state));
              onDecided(outcome);
            }}
          />
        </>
      )}
    </article>
  );
}
