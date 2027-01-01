/* How a ticket would be split at its blocker. The demo has no merge rule to run, so it answers a reduced
   one over its sample: the tickets named, and everything open under them, move; none follows another;
   the rest stay. The write is refused as every demo write is, so this read is all of the dialog it has. */

import type { Issue, SplitPlan, SplitStuck, SplitTicket, SplitWaiter } from '../../../types';
import { isHumanWork } from '../../../lib/humanWork';
import { badRequest, get, json, notFound, type Route } from '../router';
import type { DemoState } from '../state';

/** The one stamp every demo plan carries: nothing in the demo changes under a dialog. */
const STAMP = 'demo';

const columnOf = (state: DemoState, issue: Issue) => state.statuses.find((status) => status.id === issue.statusId);
const isOpen = (state: DemoState, issue: Issue) => {
  const column = columnOf(state, issue);
  return column !== undefined && !column.isTerminal;
};

/**
 * Why the board calls an open ticket under an epic stuck, or null: it is a person's own work and its parent
 * is not, so the reason starts on it. The reduced form of the server's rule, which also weighs pauses and
 * the runners on the line.
 */
export function stuckOf(state: DemoState, issue: Issue): string | null {
  if (issue.parentKey === null || !isOpen(state, issue) || columnOf(state, issue)?.isDeferred) return null;
  const parent = state.issues.find((candidate) => candidate.key === issue.parentKey);
  if (parent === undefined || !isHumanWork(issue.humanWork) || isHumanWork(parent.humanWork)) return null;
  return 'It is a person\'s own work, and nobody has done it yet.';
}

/** Every ticket under `key`, at any depth, in the sample's order. */
function under(state: DemoState, key: string): Issue[] {
  const keys = new Set([key]);
  const found: Issue[] = [];
  let grew = true;
  while (grew) {
    grew = false;
    for (const issue of state.issues) {
      if (issue.parentKey !== null && keys.has(issue.parentKey) && !keys.has(issue.key)) {
        keys.add(issue.key);
        found.push(issue);
        grew = true;
      }
    }
  }
  return state.issues.filter((issue) => found.includes(issue));
}

/** The epic a key is split at: the nearest epic above it, or itself where it is one or has none. */
function splitAt(state: DemoState, issue: Issue): Issue {
  if (issue.type === 'epic') return issue;
  let above = issue.parentKey === null ? undefined : state.issues.find((candidate) => candidate.key === issue.parentKey);
  while (above !== undefined) {
    if (above.type === 'epic') return above;
    above = above.parentKey === null ? undefined : state.issues.find((candidate) => candidate.key === above?.parentKey);
  }
  return issue;
}

const ticketOf = (state: DemoState, issue: Issue): SplitTicket => ({
  key: issue.key,
  type: issue.type,
  title: issue.title,
  parentKey: issue.parentKey,
  status: columnOf(state, issue)?.name ?? '',
  waitsOn: null,
});

export function splitPlanOf(state: DemoState, asked: Issue, query: URLSearchParams): SplitPlan | { error: string } {
  const epic = splitAt(state, asked);
  const below = under(state, epic.key);
  const byKey = new Map(below.map((issue) => [issue.key, issue]));

  const named = [...query.getAll('blocked'), ...(asked.key === epic.key ? [] : [asked.key])];
  const kept = new Set(query.getAll('stays'));
  for (const key of [...named, ...kept]) {
    const issue = byKey.get(key);
    if (issue === undefined || !isOpen(state, issue)) return { error: `${key} is not an open ticket under ${epic.key}.` };
  }

  const going = new Set<string>();
  for (const key of new Set(named)) for (const issue of [byKey.get(key)!, ...under(state, key)]) going.add(issue.key);

  const movable = (issue: Issue) => isOpen(state, issue) && !columnOf(state, issue)?.isDeferred;
  const moves = below.filter((issue) => going.has(issue.key) && !kept.has(issue.key) && movable(issue));
  const movedKeys = new Set(moves.map((issue) => issue.key));
  const stays = below.filter((issue) => isOpen(state, issue) && !movedKeys.has(issue.key));
  const done = below.filter((issue) => !isOpen(state, issue)).length;

  const elsewhere: SplitWaiter[] = [];
  for (const issue of state.issues) {
    if (issue.key === epic.key || byKey.has(issue.key) || !isOpen(state, issue)) continue;
    const waitsOn = issue.dependsOnKeys.find((key) => movedKeys.has(key));
    if (waitsOn !== undefined) elsewhere.push({ key: issue.key, title: issue.title, waitsOn });
  }
  const waitOnEpic: SplitWaiter[] = state.issues
    .filter((issue) => isOpen(state, issue) && issue.dependsOnKeys.includes(epic.key))
    .map((issue) => ({ key: issue.key, title: issue.title, waitsOn: epic.key }));

  const stuck: SplitStuck[] = [];
  if (named.length === 0) {
    for (const issue of below) {
      const why = stuckOf(state, issue);
      if (why !== null) stuck.push({ key: issue.key, title: issue.title, why });
    }
  }

  const whole = done === 0 && stays.length === 0;
  return {
    key: epic.key,
    moves: moves.map((issue) => ticketOf(state, issue)),
    cuts: [],
    stays: stays.map((issue) => ticketOf(state, issue)),
    done,
    elsewhere,
    waitOnEpic,
    stuck,
    hidden: 0,
    whole,
    title: whole ? null : `${epic.title}, part 2`,
    closes: whole
      ? `${epic.key} is parked until what it waits for is settled.`
      : stays.length === 0
        ? `${epic.key} can close now.`
        : `${epic.key} can close once ${stays.map((issue) => issue.key).join(', ')} ${stays.length === 1 ? 'is' : 'are'} done.`,
    refusal: null,
    stamp: STAMP,
    // Present where the opened ticket has nothing under it. The demo reads no criteria.
    criteria: under(state, asked.key).length === 0 ? [] : undefined,
  };
}

export const routes: Route[] = [
  get('/api/issues/:key/split', (ctx) => {
    const issue = ctx.state.issues.find((candidate) => candidate.key === ctx.params.key);
    if (issue === undefined) return notFound(`There is no issue ${ctx.params.key}.`);
    const plan = splitPlanOf(ctx.state, issue, ctx.query);
    return 'error' in plan ? badRequest(plan.error) : json(plan);
  }),
];
