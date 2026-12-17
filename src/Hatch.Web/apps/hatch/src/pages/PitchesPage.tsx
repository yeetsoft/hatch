import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button, PageHeader } from '@hatch/ui';
import { getPitch, getPitches } from '../api/client';
import { PitchCard, PitchCards } from '../components/PitchCard';
import { PitchDecidedList, PitchDecidedRow } from '../components/PitchDecidedList';
import { ScopeGate } from '../components/ScopeGate';
import { message } from '../lib/errors';
import { waitingCountWords, waitingRequest } from '../lib/pitches';
import type { VerdictOutcome } from '../lib/pitches';
import { useLoaded } from '../lib/useLoaded';
import { useScope } from '../lib/useScope';
import type { Pitch, PitchesPage } from '../types';

/** How long the key of an epic a yes filed stays above the next card. */
const FILED_NOTICE_MS = 6000;

/** One empty list, so an unscoped read hands the decided list the same `ids` each render. */
const NO_IDS: number[] = [];

interface WaitingView {
  page: PitchesPage;
  /** The scope this was fetched under, in the form `scopeKey` below takes. */
  scopeKey: string;
}

/**
 * Pitches waiting on a yes or a no, one at a time, and the ones already decided.
 *
 * It narrows to the tab's scope as the Ballot does. `?view=decided` is the
 * decided list, and `?pitch=ID` is that one pitch - the card where it waits,
 * its decided row where it does not - which is where an epic's "From pitch"
 * link lands.
 */
export function PitchesPage() {
  return (
    <ScopeGate>
      <PitchesContent />
    </ScopeGate>
  );
}

function PitchesContent() {
  const scope = useScope();
  const [params, setParams] = useSearchParams();

  const decidedView = params.get('view') === 'decided';
  const oneId = Number(params.get('pitch'));
  const one = Number.isInteger(oneId) && oneId > 0 ? oneId : null;

  /* Set with replace so the scope in the same query survives and Back does not
     step through the switch. */
  const setView = (decided: boolean) => {
    const next = new URLSearchParams(params);
    next.delete('pitch');
    if (decided) next.set('view', 'decided');
    else next.delete('view');
    setParams(next, { replace: true });
  };

  const ids = scope.isScoped ? scope.ids : NO_IDS;
  /* The scope in force, as one string: `scope.ids` is empty until the
     provider's own project list lands, so a read made before that was made
     unscoped, and this is what tells the two apart. */
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  const load = useCallback(
    async (): Promise<WaitingView> => ({ page: await getPitches(waitingRequest(ids)), scopeKey }),
    [ids, scopeKey],
  );
  const { data, error, reload } = useLoaded<WaitingView>(load);

  const [filed, setFiled] = useState<string | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(timer.current), []);

  const decided = useCallback(
    (outcome: VerdictOutcome) => {
      clearTimeout(timer.current);
      setFiled(outcome.filed);
      if (outcome.filed) timer.current = setTimeout(() => setFiled(null), FILED_NOTICE_MS);
      void reload();
    },
    [reload],
  );

  const current = data !== null && scope.loaded && data.scopeKey === scopeKey;

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data || !current) return <p className="text-muted">Loading…</p>;

  const total = data.page.total;

  return (
    <div className="hatch-page">
      <PageHeader title="Pitches" description={waitingCountWords(total)} />

      {error && <p className="text-danger">{error}</p>}

      <div className="hatch-ballot-switch" role="group" aria-label="View">
        <button type="button" aria-pressed={!decidedView && one === null} onClick={() => setView(false)}>
          One at a time
        </button>
        <button type="button" aria-pressed={decidedView} onClick={() => setView(true)}>
          Decided
        </button>
      </div>

      {filed && (
        <p className="hatch-pitch-filed" role="status">
          Filed <Link to={`/issues/${filed}`}>{filed}</Link>
        </p>
      )}

      {one !== null ? (
        <OnePitch key={one} id={one} onDecided={decided} onQueue={() => setView(false)} />
      ) : decidedView ? (
        <PitchDecidedList ids={ids} waitingTotal={total} onDecided={decided} />
      ) : (
        <PitchCards pitches={data.page.pitches} onDecided={decided} onList={() => setView(true)} />
      )}
    </div>
  );
}

/** The one pitch `?pitch=` names. A waiting pitch is a card with nothing to skip
    to; a decided one is its row in the decided list. */
function OnePitch({ id, onDecided, onQueue }: { id: number; onDecided: (outcome: VerdictOutcome) => void; onQueue: () => void }) {
  const [pitch, setPitch] = useState<Pitch | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    getPitch(id).then(
      (read) => live && setPitch(read),
      (err) => live && setError(message(err)),
    );
    return () => {
      live = false;
    };
  }, [id]);

  if (error) return <p className="text-danger">{error}</p>;
  if (!pitch) return <p className="text-muted">Loading…</p>;

  return (
    <div className="hatch-pitch-one">
      {pitch.state === 'waiting' ? (
        <PitchCard pitch={pitch} canSkip={false} onSkip={() => undefined} onDecided={onDecided} />
      ) : (
        <PitchDecidedRow key={pitch.id} pitch={pitch} onDecided={onDecided} />
      )}
      <Button onClick={onQueue}>Back to the queue</Button>
    </div>
  );
}
