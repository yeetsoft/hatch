/* Proposals decided as cards: the waiting pitches one at a time, the decided list, and the one pitch an address names.
   The Steer list draws these under its Proposals view. */

import { useCallback, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { getPitch, getPitches, getPitchSources } from '../api/client';
import { PitchCard, PitchCards } from './PitchCard';
import { PitchDecidedList, PitchDecidedRow } from './PitchDecidedList';
import { PitchOrderSwitch, PitchSourceSwitch } from './PitchSwitches';
import { tabStorage } from '../lib/deployReload';
import { message } from '../lib/errors';
import {
  choiceParam,
  readOrder,
  resolveChoice,
  saveOrder,
  startingOrder,
  tallyRequest,
  tallyTotal,
  waitingRequest,
} from '../lib/pitches';
import type { Choice, VerdictOutcome } from '../lib/pitches';
import { useLoaded } from '../lib/useLoaded';
import { useScope } from '../lib/useScope';
import type { Pitch, PitchesPage, PitchOrder, PitchSourceCount } from '../types';

/** One empty list, so an unscoped read hands the decided list the same `ids` each render. */
const NO_IDS: number[] = [];

interface WaitingView {
  page: PitchesPage;
  /** The waiting pitches counted by source: the switch's counts. */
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
 * The queue (`pane` `one`) or the decided list, narrowed to the tab's scope.
 *
 * The queue is one source's pitches in one order. The own pitches are the
 * default, or the outside source with most waiting where none of them wait;
 * that is chosen once and never again while this stays drawn, so finishing a
 * queue does not jump to another. `?from=` names it and a press on the switch
 * writes it. The order is kept for the tab once a person picks one; until then
 * an outside queue starts at the agents' pick and the own queue at oldest first.
 */
export function PitchFlow({
  pane,
  onList,
  onDecided,
}: {
  pane: 'one' | 'decided';
  /** The way from an emptied queue to the decided list. */
  onList: () => void;
  /** A call landed: the list around this reads again, and says what it filed. */
  onDecided: (outcome: VerdictOutcome) => void;
}) {
  const scope = useScope();
  const [params, setParams] = useSearchParams();

  const from = params.get('from');
  /* What the person picked, not the order in force: until they pick, the order
     is the queue's own starting one, which is known only once the choice is. */
  const [picked, setPicked] = useState<PitchOrder | null>(() => readOrder(tabStorage()));

  const ids = scope.isScoped ? scope.ids : NO_IDS;
  /* The scope in force, as one string: `scope.ids` is empty until the
     provider's own project list lands, so a read made before that was made
     unscoped, and this is what tells the two apart. */
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  /* What was chosen, and for which scope: the choice is made once, from the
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

  const decided = useCallback(
    (outcome: VerdictOutcome) => {
      onDecided(outcome);
      void reload();
    },
    [onDecided, reload],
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

  return (
    <div className="hatch-pitch-flow">
      {error && <p className="text-danger">{error}</p>}
      {pane === 'decided' ? (
        <PitchDecidedList ids={ids} waitingTotal={tallyTotal(data.sources)} onDecided={decided} />
      ) : (
        <>
          <PitchSourceSwitch sources={data.sources} choice={data.choice} onPick={pickChoice} />
          <PitchOrderSwitch order={data.order} onPick={pickOrder} />
          <PitchCards
            key={`${choiceParam(data.choice)}|${data.order}`}
            pitches={data.page.pitches}
            choice={data.choice}
            order={data.order}
            onDecided={decided}
            onList={onList}
          />
        </>
      )}
    </div>
  );
}

/** The one pitch an address names. A waiting pitch is a card with nothing to skip to; a decided one is its row in the
    decided list. */
export function OnePitch({
  id,
  onDecided,
  onChanged,
  onClose,
  closeWords,
}: {
  id: number;
  /** A call on the waiting card. */
  onDecided: (outcome: VerdictOutcome) => void;
  /** A call on the decided row, which stays where it is. Where absent, `onDecided` hears it. */
  onChanged?: (outcome: VerdictOutcome) => void;
  /** Where given, a press under the pitch that leaves it, saying `closeWords`. */
  onClose?: () => void;
  closeWords?: string;
}) {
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
        <PitchCard pitch={pitch} onDecided={onDecided} />
      ) : (
        <PitchDecidedRow key={pitch.id} pitch={pitch} onDecided={onChanged ?? onDecided} />
      )}
      {onClose && <Button onClick={onClose}>{closeWords}</Button>}
    </div>
  );
}
