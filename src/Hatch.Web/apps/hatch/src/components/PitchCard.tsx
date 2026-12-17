import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { getPitch } from '../api/client';
import { PitchCalls } from './PitchCalls';
import { message } from '../lib/errors';
import { renderMarkdown } from '../lib/markdown';
import { afterWords, pitchEmptyWords, pitchQueue, verdictLine } from '../lib/pitches';
import type { VerdictOutcome } from '../lib/pitches';
import type { Pitch, PitchVerdict } from '../types';

/** Where a pitch came from: a brainstorm's key as a link to it, else a name. */
export function PitchSource({ pitch }: { pitch: Pitch }) {
  if (pitch.sourceKind === 'brainstorm')
    return (
      <>
        from brainstorm <Link to={`/issues/${pitch.source}`}>{pitch.source}</Link>
      </>
    );
  return (
    <>
      from {pitch.source}
      {pitch.filedByKey ? ' (key)' : ''}
    </>
  );
}

/** The verdicts already given, newest first. */
export function PitchVerdicts({ verdicts }: { verdicts: PitchVerdict[] | null }) {
  if (!verdicts || verdicts.length === 0) return null;
  return (
    <ul className="hatch-pitch-verdicts" aria-label="Verdicts so far">
      {verdicts.map((v) => (
        <li key={v.id}>{verdictLine(v)}</li>
      ))}
    </ul>
  );
}

/**
 * The waiting pitches one card at a time, the oldest first.
 *
 * Skip is page state only. A skipped pitch goes to the back of the queue and
 * comes round again after the last; nothing is written, so a reload starts the
 * queue over in the server's order. A pitch a call leaves waiting goes to the
 * back too, or the same card would come straight back.
 */
export function PitchCards({
  pitches,
  onDecided,
  onList,
}: {
  pitches: Pitch[];
  /** A call landed: the page reads again, and says what it filed. */
  onDecided: (outcome: VerdictOutcome) => void;
  /** The switch to the decided list. */
  onList: () => void;
}) {
  const [skipped, setSkipped] = useState<number[]>([]);
  const queue = pitchQueue(pitches, skipped);

  if (queue.length === 0)
    return (
      <div className="hatch-pitch-card hatch-pitch-clear">
        <p className="hatch-attention-empty">{pitchEmptyWords()}</p>
        <Button onClick={onList}>Show the decided list</Button>
      </div>
    );

  const current = queue[0];
  const sendBack = (id: number) => setSkipped((held) => [...held.filter((i) => i !== id), id]);

  return (
    <PitchCard
      key={current.id}
      pitch={current}
      position={`${pitches.findIndex((p) => p.id === current.id) + 1} of ${pitches.length}, oldest first`}
      canSkip={queue.length > 1}
      onSkip={() => sendBack(current.id)}
      onDecided={(outcome) => {
        if (outcome.stillWaiting) sendBack(current.id);
        onDecided(outcome);
      }}
    />
  );
}

/** One pitch, as the card the page shows it on. Reads its own verdicts, which
    the list leaves out. */
export function PitchCard({
  pitch,
  position,
  canSkip,
  onSkip,
  onDecided,
}: {
  pitch: Pitch;
  position?: string;
  canSkip: boolean;
  onSkip: () => void;
  onDecided: (outcome: VerdictOutcome) => void;
}) {
  const [full, setFull] = useState<Pitch | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    getPitch(pitch.id).then(
      (read) => live && setFull(read),
      (err) => live && setError(message(err)),
    );
    return () => {
      live = false;
    };
  }, [pitch.id]);

  const shown = full ?? pitch;

  return (
    <section className="hatch-pitch-card" aria-label="Pitch">
      <header className="hatch-pitch-card-bar">
        <strong>{pitch.projectKey}</strong>
        {position && <span className="text-muted hatch-pitch-position">{position}</span>}
      </header>

      <h2 className="hatch-pitch-title">{pitch.title}</h2>
      <p className="text-muted hatch-pitch-source">
        <PitchSource pitch={pitch} />
      </p>

      <div className="hatch-markdown hatch-pitch-body" dangerouslySetInnerHTML={{ __html: renderMarkdown(pitch.body) }} />

      <PitchVerdicts verdicts={shown.verdicts} />
      {error && <p className="text-danger">{error}</p>}
      {note && <p className="hatch-pitch-note">{note}</p>}

      <PitchCalls
        pitchId={pitch.id}
        canFile={full?.canFile ?? null}
        onDone={(outcome, call) => {
          setFull(outcome.pitch);
          setNote(afterWords(call, outcome.pitch.state));
          onDecided(outcome);
        }}
      />

      <footer className="hatch-pitch-card-foot">
        <span className="text-muted">Skip sends it to the back of the queue.</span>
        <Button disabled={!canSkip} onClick={onSkip}>
          Skip
        </Button>
      </footer>
    </section>
  );
}
