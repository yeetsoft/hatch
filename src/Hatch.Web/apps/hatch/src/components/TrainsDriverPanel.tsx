import { useCallback, useRef } from 'react';
import { Badge } from '@hatch/ui';
import { PICK_RULE, checkCell, runnerLine, watchMeter, watchWords } from '../lib/trains';
import { NO_PRESSES, RunnerPress, TrainsPresses, useTrainPresses } from './TrainsPresses';
import type { PendingAsk, PressState, TrainPresses } from './TrainsPresses';
import type { Train, TrainAside, TrainBounds, TrainRunner, TrainTest } from '../types';

/**
 * Who may drive one project's train, and why the one that does: a row for each runner, a column for each
 * test, and the board's own watch on the head.
 *
 * A pure view of the read. Nothing here works out a state: the tests, their order and their names are the
 * read's (`tests`), so a test a later release adds is drawn with no change here; each runner's result is the
 * read's own words; and the meter is measured from the moment the read was made (`readAt`), so it stands
 * still between reads.
 */
export function TrainsDriverPanel({
  id,
  tests,
  readAt,
  bounds,
  project,
  driverName,
  train,
  presses = NO_PRESSES,
  pending,
  onTaken,
}: {
  /** What the Driver button's `aria-controls` names. */
  id?: string;
  /** The project's train: its election is what the panel draws, and its presses are what it offers. */
  train: Train;
  tests: readonly TrainTest[];
  /** When the read was made, in milliseconds. */
  readAt: number;
  bounds: TrainBounds;
  /** The project's key, for the heading. */
  project: string;
  /** Who drives, or null where nobody can. */
  driverName: string | null;
  /** The calls a press makes; left off, none does anything. */
  presses?: TrainPresses;
  /** A restart asked for from the driver box, to confirm at once. */
  pending?: PendingAsk | null;
  onTaken?: () => void;
}) {
  const election = train.election;
  const root = useRef<HTMLElement | null>(null);
  const fallbackFocus = useCallback(() => root.current?.focus(), []);
  const state = useTrainPresses({ train, pending, onTaken, fallbackFocus });
  const asides = new Map((election.setAside ?? []).map((a) => [a.runner, a]));
  const asOf = new Date(readAt);
  const meter = watchMeter(election.watch, asOf);
  const headingId = id ? `${id}-heading` : undefined;

  return (
    <section id={id} ref={root} tabIndex={-1} className="hatch-trains-panel" aria-labelledby={headingId}>
      <div className="hatch-trains-panel-sec">
        <h4 id={headingId} className="hatch-trains-panel-head">
          Who may drive {project}, and why {driverName ?? 'nobody'} does
        </h4>
        <table className="hatch-trains-elect">
          <caption className="hatch-visually-hidden">Each runner, and whether it passes each test for driving {project}'s train</caption>
          <thead>
            <tr>
              <th scope="col">Runner</th>
              {tests.map((test) => (
                <th key={test.id} scope="col" className="hatch-trains-elect-test">
                  {test.name}
                </th>
              ))}
              <th scope="col">So</th>
              <th scope="col" className="hatch-trains-do-col">
                <span className="hatch-visually-hidden">Set aside</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {election.runners.map((runner) => (
              <RunnerRow
                key={runner.name}
                runner={runner}
                tests={tests}
                asOf={asOf}
                goneSeconds={bounds.runnerGoneSeconds}
                aside={asides.get(runner.name)}
                project={project}
                state={state}
                presses={presses}
              />
            ))}
          </tbody>
        </table>
        <p className="hatch-trains-panel-rule">{PICK_RULE}</p>
      </div>

      <div className="hatch-trains-panel-sec">
        <h4 className="hatch-trains-panel-head">The board's own watch</h4>
        <div className="hatch-trains-watch">
          <div>{watchWords(election.watch)}</div>
          {meter !== null && (
            <>
              <div
                className="hatch-trains-meter"
                role="progressbar"
                aria-label="How long the board has waited on the head"
                aria-valuemin={0}
                aria-valuenow={meter.elapsed}
                aria-valuemax={meter.bound}
                aria-valuetext={meter.words}
              >
                <i style={{ width: `${meter.percent}%` }} />
              </div>
              <span className="hatch-trains-meter-words">{meter.words}</span>
            </>
          )}
        </div>
      </div>

      <TrainsPresses train={train} state={state} presses={presses} readAt={readAt} />
    </section>
  );
}

function RunnerRow({
  runner,
  tests,
  asOf,
  goneSeconds,
  aside,
  project,
  state,
  presses,
}: {
  runner: TrainRunner;
  tests: readonly TrainTest[];
  asOf: Date;
  goneSeconds: number;
  aside: TrainAside | undefined;
  project: string;
  state: PressState;
  presses: TrainPresses;
}) {
  return (
    <tr className={runner.drives ? 'hatch-trains-elect-drives' : undefined}>
      <th scope="row" className="hatch-trains-elect-runner">
        <div className="hatch-trains-elect-name">{runner.name}</div>
        <div className="hatch-trains-elect-sub">{runnerLine(runner, asOf, goneSeconds)}</div>
      </th>
      {tests.map((test, i) => {
        const cell = checkCell(runner.checks[i] ?? 'not-reached');
        return (
          <td key={test.id} className="hatch-trains-elect-cell">
            <span className={`hatch-trains-check hatch-trains-check--${cell.tone}`} aria-hidden="true">
              {cell.mark}
            </span>
            <span className="hatch-visually-hidden">{cell.words}</span>
          </td>
        );
      })}
      <td className="hatch-trains-elect-so">
        {runner.drives && <Badge tone="primary">Driver</Badge>}
        {runner.chosen === true && <Badge tone="success">Chosen</Badge>} {runner.result}
      </td>
      <td className="hatch-trains-do-cell">
        <RunnerPress runner={runner} aside={aside} project={project} state={state} presses={presses} asOf={asOf} />
      </td>
    </tr>
  );
}
