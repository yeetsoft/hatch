/* Whether a person's own open work can be started, by the server's rule: not
   paused, no start date ahead, and nothing waited on - its own dependencies, or
   else the nearest ancestor's that are still open. */

import { isHumanWork } from '../../lib/humanWork';
import { isWaiting } from '../../lib/schedule';
import type { HumanWorkState, Issue } from '../../types';
import { parkedOf } from './cards';
import type { DemoState } from './state';

/** The first of `issue` and its ancestors with a dependency that is not done, and those keys. */
function unmetOf(state: DemoState, issue: Issue): { holder: Issue | null; keys: string[] } {
  const byKey = new Map(state.issues.map((candidate) => [candidate.key, candidate]));
  const terminal = new Set(state.statuses.filter((status) => status.isTerminal).map((status) => status.id));
  const open = (key: string) => {
    const target = byKey.get(key);
    return target !== undefined && !terminal.has(target.statusId);
  };

  const seen = new Set<string>();
  let holder: Issue | undefined = issue;
  while (holder !== undefined && !seen.has(holder.key)) {
    seen.add(holder.key);
    const keys = holder.dependsOnKeys.filter(open);
    if (keys.length > 0) return { holder, keys };
    holder = holder.parentKey === null ? undefined : byKey.get(holder.parentKey);
  }
  return { holder: null, keys: [] };
}

/** Null for anything that is not open human work. */
export function humanWorkStateOf(state: DemoState, issue: Issue): HumanWorkState | null {
  if (!isHumanWork(issue.humanWork)) return null;

  const column = state.statuses.find((status) => status.id === issue.statusId);
  if (column === undefined || column.isTerminal || column.isDeferred) return null;

  const startsAt = isWaiting(issue.readyAt, state.now) ? issue.readyAt : null;
  const { holder, keys } = unmetOf(state, issue);

  return {
    ready: parkedOf(state, issue) === null && startsAt === null && keys.length === 0,
    startsAt,
    waitsOn: keys,
    waitsOnFrom: holder === null || holder.key === issue.key ? null : holder.key,
    // The demo has one project, so nothing is outside the reader's scope.
    waitsOnBeyondScope: false,
  };
}
