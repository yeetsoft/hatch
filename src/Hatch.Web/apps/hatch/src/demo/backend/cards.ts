/* The board's cards, worked out from the sample's issues. The sample holds
   source facts, so what a card adds - the open questions, when it entered its
   column - is read off the sample's own questions and events here. */

import type { Issue, IssueCard, Parked, ParkedWaitsFor, Question, SplitLineage } from '../../types';
import { humanWorkStateOf } from './humanWorkState';
import type { DemoState } from './state';

/** The questions on `key` nobody has answered. */
export function openQuestionsOf(questions: Question[], key: string): Question[] {
  return questions.filter((question) => question.issueKey === key && question.answers.length === 0);
}

/** When `issue` entered the column it stands in: the newest move into it, else the day it was made. */
export function enteredColumnAt(state: DemoState, issue: Issue): string {
  const events = state.events[issue.key] ?? [];
  const move = events.find((event) => event.kind === 'status_changed' && event.payload?.toId === issue.statusId);
  return move?.at ?? issue.createdAt;
}

/**
 * Why `issue` is parked, or null where it is not: paused - by its project, by its own level or by the
 * nearest ancestor that sets one, in that order - and standing in a column the board draws that is not a
 * done column. When is the newest change of the pausing issue to paused, else the day it was made, and
 * never before `issue` itself was; who is that change's actor.
 */
export function parkedOf(state: DemoState, issue: Issue): Parked | null {
  const column = state.statuses.find((status) => status.id === issue.statusId);
  if (column === undefined || column.isTerminal || column.isDeferred) return null;

  const floor = (at: string): string => (Date.parse(at) < Date.parse(issue.createdAt) ? issue.createdAt : at);

  if (state.project.priority === 'paused') {
    return { pause: 'project', from: null, since: floor(state.project.priorityAt ?? issue.createdAt), by: state.project.priorityBy };
  }

  const own = issue.priorityOwn === 'paused';
  const from = own ? issue.key : issue.priorityOwn === 'inherit' && issue.priority === 'paused' ? issue.priorityFrom : null;
  if (from === null) return null;

  const source = state.issues.find((candidate) => candidate.key === from);
  const began = (state.events[from] ?? [])
    .filter((event) => event.kind === 'priority_changed' && event.payload?.to === 'paused')
    .sort((a, b) => Date.parse(b.at) - Date.parse(a.at) || b.id - a.id)[0];
  const asked = waitsForOf(state, from);
  // Kept after the question is answered, as the server keeps it; only lifting the pause clears it.
  const lookAgainOn = state.lookAgain[from];
  return {
    pause: own ? 'own' : 'ancestor',
    from: own ? null : from,
    since: floor(began?.at ?? source?.createdAt ?? issue.createdAt),
    by: began?.actor ?? null,
    ...(asked === null ? {} : { waitsFor: asked }),
    ...(lookAgainOn === undefined ? {} : { lookAgainOn }),
  };
}

/**
 * `issue`'s pause where its own day to look again has come and the question it waits for has no answer, else
 * null: the one the Ballot shows though the ticket is parked. A date comes at its midnight in UTC.
 */
export function dueParkOf(state: DemoState, issue: Issue): Parked | null {
  const parked = parkedOf(state, issue);
  if (parked?.pause !== 'own' || !parked.waitsFor || parked.waitsFor.answered) return null;
  if (!parked.lookAgainOn || Date.parse(parked.lookAgainOn) > state.now.getTime()) return null;
  return parked;
}

/**
 * Each split of `issue`, oldest first, read off its `split_off` events as the server reads them: `original` and
 * `cut` name the rest in `to`, `new` and `second` name what it was split from in `from`. A whole park names the
 * same ticket twice and has no other half, and `moved` has none either.
 */
export function splitLineageOf(state: DemoState, issue: Issue): SplitLineage[] {
  const lineage: SplitLineage[] = [];
  const events = [...(state.events[issue.key] ?? [])].sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || a.id - b.id);
  for (const event of events) {
    if (event.kind !== 'split_off') continue;
    const { role, from, to } = event.payload ?? {};
    if (typeof from !== 'string' || typeof to !== 'string') continue;
    if ((role === 'original' || role === 'cut') && to !== from) lineage.push({ kind: 'to', at: event.at, otherKey: to });
    else if (role === 'new' || role === 'second') lineage.push({ kind: 'from', at: event.at, otherKey: from });
  }
  return lineage;
}

/**
 * The question a pausing ticket waits for, and its newest answer if it has one: the server reads the link a
 * split wrote; the sample has none, so it reads the same thing off the comments, taking the newest question on
 * that ticket regardless of whether it has been answered, and shows nothing where the pausing ticket asks none.
 */
function waitsForOf(state: DemoState, source: string): ParkedWaitsFor | null {
  const comments = state.comments[source] ?? [];
  const question = comments.filter((comment) => comment.kind === 'question').sort((a, b) => b.id - a.id)[0];
  if (question === undefined) return null;

  const answer = comments.filter((comment) => comment.answersId === question.id).sort((a, b) => b.id - a.id)[0];
  const answered = answer === undefined ? null : { at: answer.createdAt, by: answer.author, body: answer.body };
  return { issueKey: source, body: question.body, ...(answered === null ? {} : { answered }) };
}

/** Whether any issue of the sample names `issue` as its parent. */
export function hasChildren(state: DemoState, issue: Issue): boolean {
  return state.issues.some((other) => other.parentKey === issue.key);
}

/** One issue as the board shows it. Every field is set by name, so nothing the
    card does not carry - the description, the specification, the child keys -
    can follow it onto the wire by being spread in. */
export function cardOf(state: DemoState, issue: Issue): IssueCard {
  return {
    key: issue.key,
    projectKey: issue.projectKey,
    type: issue.type,
    title: issue.title,
    statusId: issue.statusId,
    rank: issue.rank,
    parentKey: issue.parentKey,
    readyAt: issue.readyAt,
    dueAt: issue.dueAt,
    openQuestions: openQuestionsOf(state.questions, issue.key).length,
    category: issue.category ?? 'none',
    enteredColumnAt: enteredColumnAt(state, issue),
    activityAt: issue.updatedAt,
    aged: false,
    assignee: issue.assignee,
    contribution: issue.contribution,
    claim: issue.claim,
    expedited: issue.expedited,
    priority: issue.priority,
    priorityOwn: issue.priorityOwn,
    priorityFrom: issue.priorityFrom,
    express: issue.express,
    preApproval: issue.preApproval,
    preApprovalOwn: issue.preApprovalOwn,
    preApprovalFrom: issue.preApprovalFrom,
    preApprovalPassedOver: issue.preApprovalPassedOver,
    preApprovalPassedOverLevel: issue.preApprovalPassedOverLevel,
    priorityPassedOver: issue.priorityPassedOver,
    priorityPassedOverLevel: issue.priorityPassedOverLevel,
    pullPassedOver: issue.pullPassedOver,
    parentBeyondScope: issue.parentBeyondScope,
    childBeyondScope: issue.childBeyondScope,
    hasChildren: hasChildren(state, issue),
    fromBeyondScope: issue.fromBeyondScope,
    localModel: issue.localModel,
    localModelOwn: issue.localModelOwn,
    localModelFrom: issue.localModelFrom,
    humanWork: issue.humanWork,
    humanWorkOwn: issue.humanWorkOwn,
    humanWorkFrom: issue.humanWorkFrom,
    design: issue.design,
    designedAt: issue.designedAt,
    designDoneAt: issue.designDoneAt,
    runnerTags: issue.runnerTags,
    runnerTagsOwn: issue.runnerTagsOwn,
    runnerTagsFrom: issue.runnerTagsFrom,
    dangerousOwn: issue.dangerousOwn,
    dangerous: issue.dangerous,
    dangerousFrom: issue.dangerousFrom,
    omittedRunnersOwn: issue.omittedRunnersOwn,
    omittedRunners: issue.omittedRunners,
    stalledAt: issue.stalledAt,
    stalledWhy: issue.stalledWhy,
    held: issue.held,
    pullRequestUrl: issue.pullRequestUrl,
    onePr: issue.onePr,
    onePrOwn: issue.onePrOwn,
    onePrFrom: issue.onePrFrom,
    closedAt: issue.closedAt,
    noCode: issue.noCode,
    createdBy: issue.createdBy,
    projectPriority: state.project.priority,
    parked: parkedOf(state, issue),
    humanWorkState: humanWorkStateOf(state, issue),
  };
}

/** Board order: columns by their place, then an expedited card above the rest, then by rank. */
export function inBoardOrder(state: DemoState, issues: Issue[]): Issue[] {
  const place = new Map(state.statuses.map((status) => [status.id, status.sortOrder]));
  const column = (issue: Issue): number => place.get(issue.statusId) ?? Number.MAX_SAFE_INTEGER;
  return [...issues].sort(
    (a, b) => column(a) - column(b) || Number(b.expedited) - Number(a.expedited) || a.rank - b.rank,
  );
}

/** Every issue as a card, in board order. */
export function cardsOf(state: DemoState, issues: Issue[] = state.issues): IssueCard[] {
  return inBoardOrder(state, issues).map((issue) => cardOf(state, issue));
}
