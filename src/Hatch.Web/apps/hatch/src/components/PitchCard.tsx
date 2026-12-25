import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { getPitch } from '../api/client';
import { PitchCalls } from './PitchCalls';
import { message } from '../lib/errors';
import { renderMarkdown } from '../lib/markdown';
import {
  afterWords,
  agentsWords,
  askedWords,
  outsideWords,
  pitchEmptyWords,
  pitchPath,
  pitchQueue,
  positionWords,
  verdictLine,
} from '../lib/pitches';
import type { Choice, VerdictOutcome } from '../lib/pitches';
import type { Pitch, PitchAgents, PitchLink, PitchOrder, PitchVerdict } from '../types';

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
        <li key={v.id}>
          {verdictLine(v)}
          {v.sameAsKey && (
            <>
              {' '}
              (same as <Link to={`/issues/${v.sameAsKey}`}>{v.sameAsKey}</Link>)
            </>
          )}
        </li>
      ))}
    </ul>
  );
}

function PitchLinkList({ label, links }: { label: string; links: PitchLink[] }) {
  return (
    <div className="hatch-pitch-links-group">
      <p className="text-muted hatch-pitch-links-label" aria-hidden="true">
        {label}
      </p>
      <ul className="hatch-pitch-links" aria-label={label}>
        {links.map((l) => (
          <li key={l.id}>
            {/* The title is from outside: a text child, never markdown. */}
            <Link to={pitchPath(l.id)}>{l.title}</Link> <span className="text-muted">from {l.source}</span>
            {l.issueKey && (
              <>
                {' '}
                <Link to={`/issues/${l.issueKey}`}>{l.issueKey}</Link>
              </>
            )}
          </li>
        ))}
      </ul>
    </div>
  );
}

/** The pitches that drew on this one, and the seeds this one drew on, as links. Nothing where there are none. */
export function PitchLinks({ pitch }: { pitch: Pitch }) {
  const drawnOnBy = pitch.drawnOnBy ?? [];
  const drewOn = pitch.drewOn ?? [];
  if (drawnOnBy.length === 0 && drewOn.length === 0) return null;
  return (
    <>
      {drawnOnBy.length > 0 && <PitchLinkList label="Drawn on by" links={drawnOnBy} />}
      {drewOn.length > 0 && <PitchLinkList label="Drew on" links={drewOn} />}
    </>
  );
}

/**
 * What the keys think, as one line that opens and closes the verdicts under it.
 * Advice only: a person's call is never counted here. Nothing is drawn where no
 * key has called.
 */
export function PitchAgentsLine({ agents, open, onToggle }: { agents: PitchAgents | null; open: boolean; onToggle: () => void }) {
  const words = agentsWords(agents);
  if (!words) return null;
  return (
    <button type="button" className="hatch-pitch-agents" aria-expanded={open} onClick={onToggle}>
      {words}
    </button>
  );
}

/** A pitch's words. An outside pitch is somebody else's text, so it is drawn
    as plain text - never read as Markdown, so it carries no link, no image and
    nothing that makes the browser ask anywhere. */
export function PitchBody({ pitch }: { pitch: Pitch }) {
  if (pitch.sourceKind !== 'outside')
    return <div className="hatch-markdown hatch-pitch-body" dangerouslySetInnerHTML={{ __html: renderMarkdown(pitch.body) }} />;
  const asked = askedWords(pitch.asked);
  return (
    <>
      <p className="text-muted hatch-pitch-outside">
        {outsideWords(pitch.source)}
        {asked && <strong className="hatch-pitch-asked"> · {asked}</strong>}
      </p>
      <div className="hatch-pitch-body hatch-pitch-plain">{pitch.body}</div>
    </>
  );
}

/**
 * The waiting pitches one card at a time, in the order the page asked for.
 *
 * Skip is page state only. A skipped pitch goes to the back of the queue and
 * comes round again after the last; nothing is written, so a reload starts the
 * queue over in the server's order. A pitch a call leaves waiting goes to the
 * back too, or the same card would come straight back.
 */
export function PitchCards({
  pitches,
  choice,
  order,
  onDecided,
  onList,
}: {
  pitches: Pitch[];
  /** Whose pitches these are, which the empty state names. */
  choice: Choice;
  /** The order they came in, which the position line says. */
  order: PitchOrder;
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
        <p className="hatch-attention-empty">{pitchEmptyWords(choice)}</p>
        <Button onClick={onList}>Show the decided list</Button>
      </div>
    );

  const current = queue[0];
  const sendBack = (id: number) => setSkipped((held) => [...held.filter((i) => i !== id), id]);

  return (
    <PitchCard
      key={current.id}
      pitch={current}
      position={positionWords(pitches, current, order)}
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
  canSkip?: boolean;
  /** Where the card is one of a queue. Absent, no footer is drawn. */
  onSkip?: () => void;
  onDecided: (outcome: VerdictOutcome) => void;
}) {
  const [full, setFull] = useState<Pitch | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [open, setOpen] = useState(true);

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

      <PitchBody pitch={pitch} />
      <PitchLinks pitch={shown} />

      <PitchAgentsLine agents={shown.agents} open={open} onToggle={() => setOpen((o) => !o)} />
      {(open || !agentsWords(shown.agents)) && <PitchVerdicts verdicts={shown.verdicts} />}
      {error && <p className="text-danger">{error}</p>}
      {note && <p className="hatch-pitch-note">{note}</p>}

      <PitchCalls
        pitchId={pitch.id}
        canFile={full?.canFile ?? null}
        hasLadder={full?.hasLadder}
        onDone={(outcome, call) => {
          setFull(outcome.pitch);
          setNote(afterWords(call, outcome.pitch.state));
          onDecided(outcome);
        }}
      />

      {onSkip && (
        <footer className="hatch-pitch-card-foot">
          <span className="text-muted">Skip sends it to the back of the queue.</span>
          <Button disabled={!canSkip} onClick={onSkip}>
            Skip
          </Button>
        </footer>
      )}
    </section>
  );
}
