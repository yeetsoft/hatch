/* What a subtree adds up to. The unit is the leaf - an issue with no children;
   a childless issue is one leaf in its own column. Every plan read shares this,
   so no two of them can disagree about a number. */

import type { Issue, Rollup } from '../../../types';
import type { DemoState } from '../state';
import { columnsOf } from './columns';

/** Each issue's direct children, by parent key, in key order. */
export type ChildIndex = Map<string, Issue[]>;

/** Key order, the number after the dash counted as a number: CAFE-2 before CAFE-12. */
export function byKey(a: { key: string }, b: { key: string }): number {
  return a.key.localeCompare(b.key, undefined, { numeric: true });
}

export function childIndexOf(state: DemoState): ChildIndex {
  const index: ChildIndex = new Map();
  for (const issue of [...state.issues].sort(byKey)) {
    if (issue.parentKey === null) continue;
    const list = index.get(issue.parentKey) ?? [];
    list.push(issue);
    index.set(issue.parentKey, list);
  }
  return index;
}

/** `root` and everything below it, each once. */
export function subtreeOf(index: ChildIndex, root: Issue): Issue[] {
  const seen = new Set<string>();
  const found: Issue[] = [];
  const walk = (issue: Issue): void => {
    if (seen.has(issue.key)) return;
    seen.add(issue.key);
    found.push(issue);
    for (const child of index.get(issue.key) ?? []) walk(child);
  };
  walk(root);
  return found;
}

/** What the subtrees of `roots` add up to. */
export function rollupOver(state: DemoState, roots: Issue[], index: ChildIndex = childIndexOf(state)): Rollup {
  const nodes = new Map<string, Issue>();
  for (const root of roots) for (const issue of subtreeOf(index, root)) nodes.set(issue.key, issue);

  const terminal = new Set(state.statuses.filter((status) => status.isTerminal).map((status) => status.id));
  const counts = new Map<number, number>();
  let leaves = 0;
  let done = 0;
  for (const issue of nodes.values()) {
    if ((index.get(issue.key) ?? []).length > 0) continue;
    leaves += 1;
    if (terminal.has(issue.statusId)) done += 1;
    counts.set(issue.statusId, (counts.get(issue.statusId) ?? 0) + 1);
  }

  const waiting = state.questions.filter((question) => question.answers.length === 0 && nodes.has(question.issueKey)).length;
  const slices = columnsOf(state)
    .filter((status) => counts.has(status.id))
    .map((status) => ({ statusId: status.id, count: counts.get(status.id) ?? 0 }));
  return { leaves, done, waiting, slices };
}

export function rollupOf(state: DemoState, issue: Issue, index: ChildIndex = childIndexOf(state)): Rollup {
  return rollupOver(state, [issue], index);
}
