/* What the loop would pick up: every issue a pass looks at and why it can or
   cannot move, and the one it would take next. The judging is the board's own
   rules in small - a person's question, a dependency, a date - read off the
   state on each request, so a write shows in the next read. */

import type { Issue, QueueEntry, Runner, RunnerReason, Status, Work } from '../../../types';
import { runnerActivity } from '../../../lib/runners';
import { cardsOf, inBoardOrder } from '../cards';
import { isUnder } from '../filters';
import { get, json, noContent, type Route, type RouteContext } from '../router';
import type { DemoState } from '../state';
import { implementationColumn, isOpen, nextColumn } from './columns';

type Blocked = Pick<QueueEntry, 'blocked' | 'blockedKind'>;

/** One issue a pass looks at, with the move it would make. */
interface Step {
  issue: Issue;
  from: Status;
  to: Status | null;
  playbook: Work['playbook'];
  blocked: Blocked;
}

const CLEAR: Blocked = { blocked: null, blockedKind: null };

function plural(count: number): string {
  return count === 1 ? '' : 's';
}

/** The sentence a list of keys reads as: `A`, `A and B`, `A, B and C`. */
function listOf(keys: string[]): string {
  return keys.length === 1 ? keys[0] : `${keys.slice(0, -1).join(', ')} and ${keys[keys.length - 1]}`;
}

/** Why the pass folds past `issue`, the first that applies, or nothing where it is clear. */
function blockedOf(state: DemoState, issue: Issue, to: Status | null): Blocked {
  const holds = state.questions.filter((question) => question.issueKey === issue.key && question.answers.length === 0 && question.level === 'hold');
  if (holds.length > 0) {
    return { blocked: `${holds.length} unanswered question${plural(holds.length)} - it is waiting on a person, not on an agent`, blockedKind: 'person' };
  }

  const implementation = implementationColumn(state);
  if (to !== null && implementation !== null && to.id === implementation.id) {
    const unmet = issue.dependsOnKeys.filter((key) => {
      const target = state.issues.find((other) => other.key === key);
      return target !== undefined && !state.statuses.some((status) => status.id === target.statusId && status.isTerminal);
    });
    if (unmet.length > 0) {
      const sentence =
        unmet.length === 1
          ? `${unmet[0]} is not done, and this cannot be implemented until it is`
          : `${listOf(unmet)} are not done, and this cannot be implemented until they are`;
      return { blocked: sentence, blockedKind: 'dependency' };
    }
  }

  if (issue.readyAt !== null && Date.parse(issue.readyAt) > state.now.getTime()) {
    return { blocked: `not workable until ${issue.readyAt.slice(0, 10)}`, blockedKind: 'other' };
  }
  return CLEAR;
}

/** Every issue outside the terminal and deferred columns, in board order, each with its move. */
function stepsOf(state: DemoState): Step[] {
  return inBoardOrder(state, state.issues.filter((issue) => isOpen(state, issue))).flatMap((issue) => {
    const from = state.statuses.find((status) => status.id === issue.statusId);
    if (from === undefined) return [];
    const to = nextColumn(state, from);
    const playbook =
      to === null
        ? null
        : (state.playbooks.find(
            (row) => row.fromStatusId === from.id && row.toStatusId === to.id && (row.types.length === 0 || row.types.includes(issue.type)),
          ) ?? null);
    return [{ issue, from, to, playbook, blocked: blockedOf(state, issue, to) }];
  });
}

function whenOf(at: string): string {
  return `${at.slice(0, 10)} ${at.slice(11, 16)} UTC`;
}

/** The runners a step could be given to, and the live ones that cannot be and why. */
function takersOf(state: DemoState): { takers: string[]; untaken: RunnerReason[] } {
  const live: Runner[] = state.runners.filter((runner) => runnerActivity(runner, state.now) !== 'gone');
  const takers = live.filter((runner) => runnerActivity(runner, state.now) !== 'exhausted').map((runner) => runner.name).sort();
  const untaken = live.flatMap((runner) =>
    runnerActivity(runner, state.now) === 'exhausted' && runner.exhaustedUntil !== null
      ? [{ runner: runner.name, reason: `out of usage until ${whenOf(runner.exhaustedUntil)}` }]
      : [],
  );
  return { takers, untaken };
}

function entryOf(state: DemoState, step: Step, withTakers: boolean, withDescriptions: boolean): QueueEntry {
  const entry: QueueEntry = {
    issue: withDescriptions ? step.issue : { ...step.issue, description: '', specification: '' },
    fromStatus: step.from,
    toStatus: step.to,
    blocked: step.blocked.blocked,
    kind: 'advance',
    hop: false,
    hopKind: null,
    hopUnder: null,
    clearNote: null,
    model: step.playbook === null ? null : step.playbook.model,
    deniedTools: step.playbook === null ? null : step.playbook.deniedTools,
    blockedKind: step.blocked.blockedKind,
    projectPriority: state.project.priority,
  };
  if (withTakers && step.blocked.blocked === null) {
    const { takers, untaken } = takersOf(state);
    entry.takers = takers;
    if (takers.length < 2) entry.untaken = untaken;
  }
  return entry;
}

function nextOf({ state, query }: RouteContext): Work | null {
  const ancestorKey = query.get('ancestorKey');
  // Right to left, the top of each column down: what is nearest done goes first.
  // A column with no playbook for the move has no one to dispatch.
  const step = [...stepsOf(state)]
    .sort((a, b) => b.from.sortOrder - a.from.sortOrder)
    .find((one) => one.blocked.blocked === null && one.playbook !== null && (ancestorKey === null || isUnder(state, one.issue, ancestorKey)));
  if (step === undefined) return null;
  return {
    issue: step.issue,
    fromStatus: step.from,
    toStatus: step.to,
    playbook: step.playbook,
    children: cardsOf(state, state.issues.filter((issue) => issue.parentKey === step.issue.key)),
    questions: state.questions.filter((question) => question.issueKey === step.issue.key),
    blocked: null,
  };
}

export const routes: Route[] = [
  get('/api/work/queue', ({ state, query }) => {
    const withTakers = query.get('takers') === 'true';
    const withDescriptions = query.get('descriptions') !== 'false';
    return json(stepsOf(state).map((step) => entryOf(state, step, withTakers, withDescriptions)));
  }),
  get('/api/work/next', (ctx) => {
    const work = nextOf(ctx);
    return work === null ? noContent() : json(work);
  }),
];
