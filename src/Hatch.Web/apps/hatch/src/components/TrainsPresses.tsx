import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { Button } from '@hatch/ui';
import {
  LEAVES_NONE_WARNING,
  asideAsk,
  asideLine,
  canChoose,
  chooseLabel,
  chosenWho,
  restartAsk,
  restartLine,
} from '../lib/trains';
import type { Train, TrainAside, TrainRunner } from '../types';
import type { RefObject } from 'react';

/**
 * The three presses a person may make on a standing train, and what the last of them came to. Each press is a
 * call the board answers; none merges, approves or moves a ticket. Whether the caller may press is the read's
 * (`election.press`), never worked out here: where it is not, every press is drawn greyed with the board's own
 * sentence, once.
 */
export interface TrainPresses {
  restart: (project: string) => Promise<unknown>;
  setAside: (project: string, runner: string) => Promise<unknown>;
  putBack: (project: string, runner: string) => Promise<unknown>;
  choose: (project: string, runner: string) => Promise<unknown>;
  clear: (project: string) => Promise<unknown>;
}

/** Presses that do nothing: for a dialog drawn with no board behind it. */
export const NO_PRESSES: TrainPresses = {
  restart: async () => undefined,
  setAside: async () => undefined,
  putBack: async () => undefined,
  choose: async () => undefined,
  clear: async () => undefined,
};

/** A press asked for from outside the panel - the driver box's Restart - and the element to give focus back to. */
export interface PendingAsk {
  opener: HTMLElement | null;
}

export type Asking = { kind: 'restart' } | { kind: 'aside'; runner: string };

/** The id of the scope a refusal is shown beside. */
export type Scope = 'restart' | 'choose' | 'clear' | `aside:${string}`;

/** Who may press, and what is written when they do. One line, under the presses. */
export const PRESS_NOTE =
  'An owner of the project, or an admin, may press these. Anybody else sees them greyed out, with the board\'s sentence. Each press is written on the head ticket\'s trail, with who pressed it.';

/** What the presses share: the press in flight, the confirmation open, and the refusal last shown. The table's press cells and the cards both draw from it. */
export interface PressState {
  may: boolean;
  busy: boolean;
  /** Where every press is greyed: the caller may not, or one is in flight. */
  off: boolean;
  /** The sentence a greyed press points at, where the caller may not press. */
  describedBy: string | undefined;
  refusalId: string;
  refusal: string;
  asking: Asking | null;
  failed: { scope: Scope; text: string } | null;
  confirmRef: RefObject<HTMLDivElement | null>;
  ask: (what: Asking) => void;
  cancel: () => void;
  press: (scope: Scope, call: () => Promise<unknown>, closes: boolean) => Promise<void>;
}

export function useTrainPresses({
  train,
  pending,
  onTaken,
  fallbackFocus,
}: {
  train: Train;
  /** A restart asked for from the driver box. */
  pending?: PendingAsk | null;
  /** Called once `pending` has been taken up. */
  onTaken?: () => void;
  /** Where focus goes when the press that opened a confirmation is no longer there. */
  fallbackFocus?: () => void;
}): PressState {
  const may = train.election.press.may;
  const refusal = train.election.press.refusal ?? 'You may not change who drives this train.';
  const noteId = useId();
  const refusalId = `${noteId}-refusal`;

  const [asking, setAsking] = useState<Asking | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState<{ scope: Scope; text: string } | null>(null);
  const opener = useRef<HTMLElement | null>(null);
  const confirmRef = useRef<HTMLDivElement | null>(null);
  const wasAsking = useRef(false);

  /* A confirmation takes focus on open, and returns it to the press that opened it on close. */
  useEffect(() => {
    if (asking !== null) {
      confirmRef.current?.querySelector<HTMLElement>('[data-primary]')?.focus();
    } else if (wasAsking.current) {
      const back = opener.current;
      if (back?.isConnected && !(back as HTMLButtonElement).disabled) back.focus();
      else fallbackFocus?.();
    }
    wasAsking.current = asking !== null;
  }, [asking, fallbackFocus]);

  useEffect(() => {
    if (!pending) return;
    if (may) {
      opener.current = pending.opener;
      setAsking({ kind: 'restart' });
      setFailed(null);
    }
    onTaken?.();
    // Taken once per ask: `pending` is a new object for each press.
  }, [pending]); // eslint-disable-line react-hooks/exhaustive-deps

  const ask = useCallback((what: Asking) => {
    opener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    setFailed(null);
    setAsking(what);
  }, []);

  /* One press at a time. The board's own sentence is shown beside the press that was refused. */
  const press = useCallback(async (scope: Scope, call: () => Promise<unknown>, closes: boolean) => {
    setBusy(true);
    setFailed(null);
    try {
      await call();
    } catch (e) {
      setFailed({ scope, text: e instanceof Error ? e.message : String(e) });
    } finally {
      if (closes) setAsking(null);
      setBusy(false);
    }
  }, []);

  return {
    may,
    busy,
    off: !may || busy,
    describedBy: may ? undefined : refusalId,
    refusalId,
    refusal,
    asking,
    failed,
    confirmRef,
    ask,
    cancel: () => setAsking(null),
    press,
  };
}

/** The press cell of one runner's row: Set aside or Put back, and who set it aside. */
export function RunnerPress({
  runner,
  aside,
  project,
  state,
  presses,
  asOf,
}: {
  runner: TrainRunner;
  aside: TrainAside | undefined;
  project: string;
  state: PressState;
  presses: TrainPresses;
  asOf: Date;
}) {
  const scope: Scope = `aside:${runner.name}`;
  return (
    <>
      {aside && <div className="hatch-trains-do-aside">{asideLine(aside, asOf)}</div>}
      {aside ? (
        <Button
          disabled={state.off}
          aria-describedby={state.describedBy}
          aria-label={`Put ${runner.name} back`}
          onClick={() => void state.press(scope, () => presses.putBack(project, runner.name), false)}
        >
          Put back
        </Button>
      ) : (
        <Button
          disabled={state.off}
          aria-describedby={state.describedBy}
          aria-label={`Set ${runner.name} aside`}
          onClick={() => state.ask({ kind: 'aside', runner: runner.name })}
        >
          Set aside
        </Button>
      )}
      {state.failed?.scope === scope && (
        <p role="alert" className="hatch-trains-do-refused">
          {state.failed.text}
        </p>
      )}
    </>
  );
}

export function TrainsPresses({
  train,
  state,
  presses,
  readAt,
}: {
  train: Train;
  state: PressState;
  presses: TrainPresses;
  /** When the read was made, in milliseconds. */
  readAt: number;
}) {
  const { election, project } = train;
  const driverName = train.driver.name;
  const asOf = new Date(readAt);
  const hearSeconds = election.hearSeconds ?? 0;
  const { may, busy, asking, failed, off, describedBy, refusalId, confirmRef } = state;
  const [listing, setListing] = useState(false);
  const press = state.press;
  const driver = election.runners.find((r) => r.name === driverName);
  const chosen = election.chosen ?? null;
  const onlyOne = chooseLabel(election.runners);
  const alertFor = (scope: Scope) =>
    failed?.scope === scope ? (
      <p role="alert" className="hatch-trains-do-refused">
        {failed.text}
      </p>
    ) : null;

  const restart = election.restart ?? null;
  const line = restart ? restartLine(restart, driverName, hearSeconds, asOf) : null;

  return (
    <div className="hatch-trains-panel-sec hatch-trains-do">
      <h4 className="hatch-trains-panel-head">What you can do</h4>
      <div className="hatch-trains-do-cards">
        <div className="hatch-trains-do-card hatch-trains-do-card--rec">
          <h5 className="hatch-trains-do-title">Restart the train</h5>
          <p>
            {driverName ?? 'The driver'}'s loop stops whatever its train is in the middle of, forgets every refusal it has
            remembered, and looks at {election.watch.headKey ?? 'the head'} again. The board forgets its watch on {project}. This press merges
            nothing by itself.
          </p>
          <div className="hatch-trains-do-foot">
            <Button
              variant="primary"
              disabled={off}
              aria-describedby={describedBy}
              onClick={() => state.ask({ kind: 'restart' })}
            >
              Restart the train
            </Button>
          </div>
          {alertFor('restart')}
        </div>

        <div className="hatch-trains-do-card">
          <h5 className="hatch-trains-do-title">{driverName === null ? 'Set a runner aside' : `Set ${driverName} aside`}</h5>
          <p>
            {driverName ?? 'A runner'} stops driving {project} until somebody puts it back.{' '}
            {driver?.leavesNone === true && <strong className="hatch-trains-do-warn">{LEAVES_NONE_WARNING}</strong>}
          </p>
          <div className="hatch-trains-do-foot">
            <Button
              disabled={off || driverName === null}
              aria-describedby={describedBy}
              onClick={() => driverName !== null && state.ask({ kind: 'aside', runner: driverName })}
            >
              {driverName === null ? 'Set a runner aside' : `Set ${driverName} aside`}
            </Button>
          </div>
        </div>

        <div className="hatch-trains-do-card">
          <h5 className="hatch-trains-do-title">Choose the driver</h5>
          <p>
            One runner drives for as long as it is able, ahead of the one running longest. Only a runner with every tick above can be chosen.
          </p>
          {chosen && (
            <p className="hatch-trains-do-chosen">
              {chosenWho(chosen, asOf)}
            </p>
          )}
          <div className="hatch-trains-do-foot">
            {onlyOne !== null ? (
              <Button disabled aria-describedby={describedBy}>
                {onlyOne}
              </Button>
            ) : (
              <Button
                disabled={off}
                aria-describedby={describedBy}
                aria-expanded={listing}
                onClick={() => setListing((on) => !on)}
              >
                Choose the driver
              </Button>
            )}
            {chosen && (
              <Button
                disabled={off}
                aria-describedby={describedBy}
                onClick={() => void press('clear', () => presses.clear(project), false)}
              >
                Clear the choice
              </Button>
            )}
          </div>
          {alertFor('clear')}
          {listing && onlyOne === null && (
            <ul className="hatch-trains-do-list" aria-label={`Runners that may be chosen to drive ${project}`}>
              {election.runners.map((r) => (
                <ChooseRow
                  key={r.name}
                  runner={r}
                  marked={chosen?.runner === r.name}
                  disabled={off || !canChoose(r)}
                  describedBy={describedBy}
                  onChoose={() => void press('choose', () => presses.choose(project, r.name), false)}
                />
              ))}
            </ul>
          )}
          {alertFor('choose')}
        </div>
      </div>

      {!may && (
        <p id={refusalId} className="hatch-trains-do-refusal">
          {state.refusal}
        </p>
      )}

      <div className="hatch-trains-do-after">
        <h4 className="hatch-trains-panel-head">After a press</h4>
        {asking !== null && (
          <div ref={confirmRef} className="hatch-trains-do-confirm" role="group" aria-label="Confirm the press">
            <p>
              {asking.kind === 'restart' ? (
                restartAsk(project, driverName, hearSeconds)
              ) : (
                <>
                  {asideAsk(project, asking.runner)}{' '}
                  {election.runners.find((r) => r.name === asking.runner)?.leavesNone === true && (
                    <strong className="hatch-trains-do-warn">{LEAVES_NONE_WARNING}</strong>
                  )}
                </>
              )}
            </p>
            <Button
              variant="primary"
              data-primary=""
              disabled={busy}
              onClick={() =>
                void press(
                  asking.kind === 'restart' ? 'restart' : `aside:${asking.runner}`,
                  () => (asking.kind === 'restart' ? presses.restart(project) : presses.setAside(project, asking.runner)),
                  true,
                )
              }
            >
              {asking.kind === 'restart' ? 'Restart the train' : `Set ${asking.runner} aside`}
            </Button>
            <Button disabled={busy} onClick={state.cancel}>
              Cancel
            </Button>
          </div>
        )}
        {line && (
          <p className={`hatch-trains-do-result hatch-trains-do-result--${line.state}`}>
            <span aria-hidden="true" className="hatch-trains-do-glyph">
              {line.state === 'silent' ? '!' : line.state === 'asked' ? '…' : '✓'}
            </span>
            <span>
              <strong>{line.lead}</strong> {line.words.slice(line.lead.length).trim()}
            </span>
          </p>
        )}
        {asking === null && !line && <p className="hatch-trains-do-none">Nothing has been pressed on {project}'s train.</p>}
        <p className="hatch-trains-do-note">{PRESS_NOTE}</p>
      </div>
    </div>
  );

}

function ChooseRow({
  runner,
  marked,
  disabled,
  describedBy,
  onChoose,
}: {
  runner: TrainRunner;
  marked: boolean;
  disabled: boolean;
  describedBy: string | undefined;
  onChoose: () => void;
}) {
  const able = canChoose(runner);
  return (
    <li className={`hatch-trains-do-runner${able ? '' : ' hatch-trains-do-runner--greyed'}`}>
      <Button disabled={disabled} aria-describedby={describedBy} onClick={onChoose}>
        {marked ? `${runner.name} (chosen)` : `Choose ${runner.name}`}
      </Button>
      {!able && <span className="hatch-trains-do-why">{runner.result}</span>}
    </li>
  );
}
