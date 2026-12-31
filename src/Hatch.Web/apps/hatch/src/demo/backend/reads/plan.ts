/* The progress reads: the plan of epics, one subtree's rollup, and the ballot
   of questions waiting on a person. All of it is counted from the state on
   each request, so a write shows in the next read. */

import { ticketPictures } from '../../../lib/ticketPictures';
import type { Ballot, BallotNode, BallotQuestion, ChildRollup, Issue, IssueRollup, Plan, PlanEntry, Question } from '../../../types';
import { cardOf, inBoardOrder } from '../cards';
import { numbersOf } from '../filters';
import { get, json, notFound, type Route } from '../router';
import type { DemoState } from '../state';
import { isParked, pausedFor } from './boardHealth';
import { isOpen } from './columns';
import { byKey, childIndexOf, rollupOf, rollupOver, subtreeOf, type ChildIndex } from './rollup';

/** The nearest epic above `issue`, or null where none stands above it. */
function epicAbove(byKeyMap: Map<string, Issue>, issue: Issue): Issue | null {
  const seen = new Set<string>();
  let parent = issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey);
  while (parent !== undefined && !seen.has(parent.key)) {
    if (parent.type === 'epic') return parent;
    seen.add(parent.key);
    parent = parent.parentKey === null ? undefined : byKeyMap.get(parent.parentKey);
  }
  return null;
}

function planOf(state: DemoState, projectIds: number[]): Plan {
  const index = childIndexOf(state);
  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));
  const inScope = (issue: Issue): boolean => projectIds.length === 0 || projectIds.includes(issue.projectId);
  const scoped = state.issues.filter(inScope).sort(byKey);

  const entryOf = (epic: Issue): PlanEntry => ({
    issue: cardOf(state, epic),
    isLeaf: (index.get(epic.key) ?? []).length === 0,
    rollup: rollupOf(state, epic, index),
    children: scoped.filter((other) => other.type === 'epic' && epicAbove(byKeyMap, other)?.key === epic.key).map(entryOf),
  });

  const epics = scoped.filter((issue) => issue.type === 'epic' && epicAbove(byKeyMap, issue) === null).map(entryOf);

  // The roots of what hangs under no epic: not an epic or an ambition, with no
  // epic above, and no loose parent of its own.
  const isLoose = (issue: Issue): boolean => issue.type !== 'epic' && issue.type !== 'ambition' && epicAbove(byKeyMap, issue) === null;
  const looseRoots = scoped.filter((issue) => {
    if (!isLoose(issue)) return false;
    const parent = issue.parentKey === null ? undefined : byKeyMap.get(issue.parentKey);
    return parent === undefined || !isLoose(parent);
  });
  return { epics, loose: rollupOver(state, looseRoots, index) };
}

function issuePlanOf(state: DemoState, issue: Issue): IssueRollup {
  const index = childIndexOf(state);
  const direct = inBoardOrder(state, index.get(issue.key) ?? []);
  const children: ChildRollup[] = direct.map((child) => ({
    issue: cardOf(state, child),
    isLeaf: (index.get(child.key) ?? []).length === 0,
    rollup: rollupOf(state, child, index),
  }));
  return { key: issue.key, rollup: rollupOf(state, issue, index), children };
}

/** The first three lines of a description, as written. */
function excerptOf(description: string): string {
  return description.split('\n').slice(0, 3).join('\n');
}

/** Oldest first, the order to answer them in. */
function oldestFirst(a: Question, b: Question): number {
  return Date.parse(a.askedAt) - Date.parse(b.askedAt) || a.id - b.id;
}

function ballotOf(state: DemoState, projectIds: number[]): Ballot {
  const index: ChildIndex = childIndexOf(state);
  const byKeyMap = new Map(state.issues.map((issue) => [issue.key, issue]));
  const open = state.questions
    .filter((question) => question.answers.length === 0)
    .filter((question) => {
      const issue = byKeyMap.get(question.issueKey);
      return issue !== undefined && !isParked(state, issue) && (projectIds.length === 0 || projectIds.includes(issue.projectId));
    })
    .sort(oldestFirst)
    .map((question) => {
      const asked = Date.parse(question.askedAt);
      const issue = byKeyMap.get(question.issueKey)!;
      return { ...question, parkedSeconds: Math.floor(pausedFor(state, issue, asked, state.now.getTime()) / 1000) };
    });

  // Every issue that holds a question, and every issue above one.
  const wanted = new Set<string>();
  for (const question of open) {
    let at = byKeyMap.get(question.issueKey);
    while (at !== undefined && !wanted.has(at.key)) {
      wanted.add(at.key);
      at = at.parentKey === null ? undefined : byKeyMap.get(at.parentKey);
    }
  }

  const terminal = new Set(state.statuses.filter((status) => status.isTerminal).map((status) => status.id));
  const nodeOf = (issue: Issue): BallotNode => ({
    key: issue.key,
    projectKey: issue.projectKey,
    type: issue.type,
    title: issue.title,
    excerpt: excerptOf(issue.description),
    isTerminal: terminal.has(issue.statusId),
    children: (index.get(issue.key) ?? []).filter((child) => wanted.has(child.key)).map(nodeOf),
    questions: open.filter((question) => question.issueKey === issue.key),
    pictures: ticketPictures(issue.specification, issue.description),
  });
  const roots = state.issues
    .filter((issue) => wanted.has(issue.key) && (issue.parentKey === null || !byKeyMap.has(issue.parentKey)))
    .sort(byKey)
    .map(nodeOf);

  const questions: BallotQuestion[] = open.map((question) => {
    const issue = byKeyMap.get(question.issueKey);
    const held = issue === undefined ? [] : subtreeOf(index, issue).filter((below) => isOpen(state, below));
    const pictures = ticketPictures(issue?.specification, issue?.description);
    return { question, holds: held.length, pictures, wentAheadOn: null, issueStatus: null, closedAt: null, merged: null, landings: null, split: null };
  });
  return { roots, questions };
}

export const routes: Route[] = [
  get('/api/plan', ({ state, query }) => json(planOf(state, numbersOf(query, 'projectId')))),
  get('/api/plan/:key', ({ state, params }) => {
    const issue = state.issues.find((candidate) => candidate.key === params.key);
    return issue === undefined ? notFound(`There is no issue ${params.key}.`) : json(issuePlanOf(state, issue));
  }),
  get('/api/ballot', ({ state, query }) => json(ballotOf(state, numbersOf(query, 'projectId')))),
];
