/**
 * The six rules of a merge train, and the key to who moves a ticket next, as words.
 *
 * One source for the merge trains dialog and for the docs page on review, pull requests and the merge train:
 * the docs test checks every rule here, at the board's default numbers, word for word against that page.
 * Each rule says what the board does today (`docs/hatch.md`, "The merge train"); none of them changes one.
 * A number is never typed here: it comes in from `GET /api/trains` - the bounds, and how often each driver
 * looks - and where the read gives none, the sentence does without it.
 */
import { secondsWords } from './trains';
import type { TrainBounds } from '../types';

/** The numbers a rule may say. `interval` is `every 5 seconds`, or null where no driver said. */
export interface RuleNumbers {
  bounds: Pick<TrainBounds, 'runnerGoneSeconds' | 'watchSeconds'>;
  interval: string | null;
}

export interface TrainRule {
  n: number;
  title: string;
  text: (numbers: RuleNumbers) => string;
}

export const TRAIN_RULES: readonly TrainRule[] = [
  {
    n: 1,
    title: 'Each project has its own train',
    text: () =>
      'Tickets in Approved wait in one line per project, and two projects never wait on each other. A project that lands on its trunk has no train.',
  },
  {
    n: 2,
    title: "The order: priority, the trunk's fix, rank",
    text: () =>
      "Highest priority first: emergency, expedited, normal, low, economy, paused. Inside one priority the ticket that fixes a failing trunk goes first, then the column's own order.",
  },
  {
    n: 3,
    title: 'Only the head moves',
    text: ({ interval }) =>
      'The head is the first ticket that is neither held nor going back, and only it is merged or brought current. ' +
      `${interval === null ? 'The' : `${interval.charAt(0).toUpperCase()}${interval.slice(1)} the`} driver merges it, brings it current, or waits for its build.`,
  },
  {
    n: 4,
    title: 'Held is stepped over. Red goes back',
    text: () =>
      "A held ticket waits for a person or for the trunk's fix, and the train goes round it; a parked ticket is not in the line at all. A conflict, or a build that fails on its own, sends a ticket back to review.",
  },
  {
    n: 5,
    title: 'A ticket boards when it is approved',
    text: () =>
      "An owner or approver moves a ticket to Approved. A pre-approved ticket boards by itself once its pull request is recorded and its branch is ready to merge or only needs bringing current; where a project's passing check approves the merge, the check does.",
  },
  {
    n: 6,
    title: 'One runner drives each train',
    text: ({ bounds }) =>
      `The longest-running live loop that may merge for the project drives, and a runner the board has not heard from in ${secondsWords(bounds.runnerGoneSeconds)} does not. ` +
      `If the head stays ready for ${secondsWords(bounds.watchSeconds)} and the driver has not acted, the board passes the train to the next runner.`,
  },
];

/** The key to who moves a ticket next: the seven kinds the read names, in the order the picture draws them. */
export const MOVER_KEY: readonly { kind: string; text: (numbers: RuleNumbers) => string }[] = [
  { kind: 'driver', text: ({ interval }) => `Acts on the head alone${interval === null ? '' : `, ${interval}`}.` },
  { kind: 'forge', text: () => 'A build that is running. Nobody on the board can hurry it.' },
  { kind: 'runner', text: () => 'A check of the branch, a pass or a session. Any live runner, between its own sessions.' },
  { kind: 'turn', text: () => 'The tickets ahead of it in the train.' },
  { kind: 'ticket', text: () => 'The ticket that fixes the trunk, or the parent whose pull request it rides.' },
  { kind: 'person', text: () => 'An approval, a merge on the forge, or a ticket only a person can unstick.' },
  { kind: 'nobody', text: () => 'Nothing on the board will move it: no runner can drive the project, or it needs a person.' },
];
