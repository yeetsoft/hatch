import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button, PageHeader } from '@hatch/ui';
import { getPitch, getPitches, getPitchSources } from '../api/client';
import { PitchCard, PitchCards } from '../components/PitchCard';
import { PitchDecidedList, PitchDecidedRow } from '../components/PitchDecidedList';
import { PitchOrderSwitch, PitchSourceSwitch } from '../components/PitchSwitches';
import { ScopeGate } from '../components/ScopeGate';
import { tabStorage } from '../lib/deployReload';
import { message } from '../lib/errors';
import {
  areaPath,
  choiceParam,
  readOrder,
  resolveChoice,
  saveOrder,
  startingOrder,
  tallyRequest,
  tallyTotal,
  waitingCountWords,
  waitingRequest,
} from '../lib/pitches';
import type { Choice, VerdictOutcome } from '../lib/pitches';
import { useLoaded } from '../lib/useLoaded';
import { useScope } from '../lib/useScope';
import type { Pitch, PitchesPage, PitchOrder, PitchSourceCount } from '../types';

/** How long what a yes filed, an epic or an area, stays above the next card. */
const FILED_NOTICE_MS = 6000;

/** One empty list, so an unscoped read hands the decided list the same `ids` each render. */
const NO_IDS: number[] = [];

interface WaitingView {
  page: PitchesPage;
  /** The waiting pitches counted by source: the switch's counts, and the header's. */
  sources: PitchSourceCount[];
  /** Whose pitches `page` holds. */
  choice: Choice;
  /** What the address's `from` said when this was fetched, and the order the person had picked, so a view for another is not shown. */
  from: string | null;
  picked: PitchOrder | null;
  /** The order in force: the pick, or the queue's own starting order. */
  order: PitchOrder;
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
 *
 * The queue is one source's pitches in one order. The own pitches are the
 * default, or the outside source with most waiting where none of them wait;
 * that is chosen once per visit and never again, so finishing a queue does not
 * jump to another. `?from=` names it and a press on the switch writes it. The
 * order is kept for the tab once a person picks one; until then an outside
 * queue starts at the agents' pick and the own queue at oldest first.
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

  const from = params.get('from');
  /* What the person picked, not the order in force: until they pick, the order
     is the queue's own starting one, which is known only once the choice is. */
  const [picked, setPicked] = useState<PitchOrder | null>(() => readOrder(tabStorage()));

  const ids = scope.isScoped ? scope.ids : NO_IDS;
  /* The scope in force, as one string: `scope.ids` is empty until the
     provider's own project list lands, so a read made before that was made
     unscoped, and this is what tells the two apart. */
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  /* What this page chose, and for which scope: the choice is made once, from the
     counts, and held. */
  const held = useRef<{ scopeKey: string; choice: Choice } | null>(null);

  const load = useCallback(async (): Promise<WaitingView> => {
    const { sources } = await getPitchSources(tallyRequest(ids));
    const choice = resolveChoice(from, sources, held.current?.scopeKey === scopeKey ? held.current.choice : null);
    held.current = { scopeKey, choice };
    const order = picked ?? startingOrder(choice);
    return { page: await getPitches(waitingRequest(ids, choice, order)), sources, choice, from, picked, order, scopeKey };
  }, [ids, scopeKey, from, picked]);
  const { data, error, reload } = useLoaded<WaitingView>(load);

  const [filed, setFiled] = useState<Pick<VerdictOutcome, 'filed' | 'area'> | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(timer.current), []);

  const decided = useCallback(
    (outcome: VerdictOutcome) => {
      clearTimeout(timer.current);
      const made = outcome.filed || outcome.area ? outcome : null;
      setFiled(made);
      if (made) timer.current = setTimeout(() => setFiled(null), FILED_NOTICE_MS);
      void reload();
    },
    [reload],
  );

  const current = data !== null && scope.loaded && data.scopeKey === scopeKey && data.from === from && data.picked === picked;

  const pickChoice = (choice: Choice) => {
    held.current = { scopeKey, choice };
    const next = new URLSearchParams(params);
    next.set('from', choiceParam(choice));
    setParams(next, { replace: true });
  };
  const pickOrder = (next: PitchOrder) => {
    saveOrder(tabStorage(), next);
    setPicked(next);
  };

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data || !current) return <p className="text-muted">Loading…</p>;

  const total = tallyTotal(data.sources);
  const queue = !decidedView && one === null;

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

      {queue && (
        <>
          <PitchSourceSwitch sources={data.sources} choice={data.choice} onPick={pickChoice} />
          <PitchOrderSwitch order={data.order} onPick={pickOrder} />
        </>
      )}

      {filed?.area && (
        <p className="hatch-pitch-filed" role="status">
          Made area <Link to={areaPath(filed.area.id)}>{filed.area.name}</Link>
        </p>
      )}
      {filed?.filed && (
        <p className="hatch-pitch-filed" role="status">
          Filed <Link to={`/issues/${filed.filed}`}>{filed.filed}</Link>
        </p>
      )}

      {one !== null ? (
        <OnePitch key={one} id={one} onDecided={decided} onQueue={() => setView(false)} />
      ) : decidedView ? (
        <PitchDecidedList ids={ids} waitingTotal={total} onDecided={decided} />
      ) : (
        <PitchCards
          key={`${choiceParam(data.choice)}|${data.order}`}
          pitches={data.page.pitches}
          choice={data.choice}
          order={data.order}
          onDecided={decided}
          onList={() => setView(true)}
        />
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
