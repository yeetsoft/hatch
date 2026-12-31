/* What is known about one ambition, worked out from the state: its
   capabilities, the epics open beneath it, and the row the Ambitions page
   draws. The progress, report and changes reads build on the same facts. */

import type { AmbitionOpenEpic, AmbitionRow, AmbitionStage, Capability, CapabilityState, Issue, IssueBudget } from '../../../types';
import { openQuestionsOf } from '../cards';
import type { DemoState } from '../state';
import { isParked } from './boardHealth';
import { columnsOf, implementationColumn, isOpen } from './columns';
import { byKey, childIndexOf, rollupOf, subtreeOf, type ChildIndex } from './rollup';

const WEEK = 7 * 86_400_000;

export interface Facts {
  ambition: Issue;
  /** In position order. */
  capabilities: Capability[];
  /** The epics that serve a capability and stand outside the terminal and deferred columns, in key order. */
  openEpics: Issue[];
  /** By epic key: whether every question waiting on it or below it is a person's, and there is one. */
  waits: Map<string, boolean>;
}

export function factsOf(state: DemoState, ambition: Issue, index: ChildIndex = childIndexOf(state)): Facts {
  const capabilities = [...(state.capabilities[ambition.key] ?? [])].sort((a, b) => a.position - b.position);
  const keys = new Set(capabilities.flatMap((capability) => capability.servedBy));
  const openEpics = state.issues.filter((issue) => keys.has(issue.key) && isOpen(state, issue)).sort(byKey);
  const waits = new Map(openEpics.map((epic) => [epic.key, rollupOf(state, epic, index).waiting > 0]));
  return { ambition, capabilities, openEpics, waits };
}

/** The open epics that serve `capability`. */
export function servingOf(facts: Facts, capability: Capability): Issue[] {
  return facts.openEpics.filter((epic) => capability.servedBy.includes(epic.key));
}

/** The colour of a capability's dot, the first that is true. */
export function capabilityStateOf(facts: Facts, capability: Capability): CapabilityState {
  if (capability.state === 'holds') return 'delivered';
  const serving = servingOf(facts, capability);
  if (serving.length === 0) return 'not-started';
  return serving.every((epic) => facts.waits.get(epic.key) === true) ? 'waiting' : 'in-progress';
}

/** The first sentence of a description as plain text, 200 characters at most. */
export function firstSentence(description: string): string {
  const plain = description
    .replace(/```[\s\S]*?```/g, ' ')
    .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1')
    .replace(/^[#>\-*\s]+/gm, '')
    .replace(/[*_`]/g, '')
    .replace(/\s+/g, ' ')
    .trim();
  const end = /[.!?](?:\s|$)/.exec(plain);
  const sentence = end === null ? plain : plain.slice(0, end.index + 1);
  return sentence.length <= 200 ? sentence : `${sentence.slice(0, 199)}…`;
}

function plural(count: number, one: string, many: string): string {
  return count === 1 ? one : many;
}

/** Where the ambition stands, and a sentence saying why. */
export function stageOf(state: DemoState, facts: Facts): { stage: AmbitionStage; why: string } {
  const status = state.statuses.find((candidate) => candidate.id === facts.ambition.statusId);
  const { capabilities, openEpics } = facts;
  if (status?.isTerminal === true) return { stage: 'done', why: 'The ambition is finished.' };
  if (status?.isDeferred === true) return { stage: 'shelved', why: 'The ambition is set aside until someone takes it up again.' };
  if (status !== undefined && status.id === columnsOf(state)[0]?.id) {
    return { stage: 'draft', why: 'It is a draft. It waits to be shaped into capabilities.' };
  }
  if (capabilities.length > 0 && capabilities.every((capability) => capability.state === 'holds')) {
    return { stage: 'complete', why: 'Every capability holds. It waits to be closed.' };
  }
  if (openEpics.length > 0) {
    const n = openEpics.length;
    return { stage: 'running', why: `${n} ${plural(n, 'epic is', 'epics are')} open under it and the work is moving.` };
  }
  return { stage: 'ready', why: 'Its capabilities are listed and no epic is open. It waits for work to start.' };
}

export function budgetOf(state: DemoState, key: string): IssueBudget {
  const totals = state.workLogs[key]?.totals;
  return { budgetUsd: null, spentUsd: totals?.costUsd ?? 0, unpricedSessions: totals?.unpricedSessions ?? 0, spent: false };
}

function openEpicRow(state: DemoState, facts: Facts, epic: Issue): AmbitionOpenEpic {
  const waiting = facts.waits.get(epic.key) === true;
  const count = state.questions.filter((question) => question.answers.length === 0 && question.issueKey === epic.key).length;
  return {
    key: epic.key,
    projectKey: epic.projectKey,
    title: epic.title,
    statusId: epic.statusId,
    statusName: state.statuses.find((status) => status.id === epic.statusId)?.name ?? '',
    serves: facts.capabilities.filter((capability) => capability.servedBy.includes(epic.key)).map((capability) => capability.position),
    waitsOnPerson: waiting,
    why: waiting ? (count > 0 ? `${count} ${plural(count, 'question waits', 'questions wait')} on a person.` : 'Something beneath it waits on a person.') : null,
  };
}

export function rowOf(state: DemoState, facts: Facts, index: ChildIndex = childIndexOf(state)): AmbitionRow {
  const { ambition, capabilities } = facts;
  const states = capabilities.map((capability) => capabilityStateOf(facts, capability));
  const count = (wanted: CapabilityState): number => states.filter((one) => one === wanted).length;
  const { stage, why } = stageOf(state, facts);
  const below = new Set(subtreeOf(index, ambition).map((issue) => issue.key));
  const shaping = state.playbooks.find((playbook) => playbook.shapesAmbition);
  const start = implementationColumn(state);
  const nameOf = (id: number | null | undefined): string | null => state.statuses.find((status) => status.id === id)?.name ?? null;

  return {
    key: ambition.key,
    projectKey: ambition.projectKey,
    title: ambition.title,
    statusId: ambition.statusId,
    statusName: nameOf(ambition.statusId) ?? '',
    stage,
    stageWhy: why,
    limit: 1,
    capabilities: capabilities.length,
    holds: count('delivered'),
    inFlight: count('in-progress'),
    waitsOnPerson: count('waiting'),
    notStarted: count('not-started'),
    newlyHolding: capabilities.filter(
      (capability) => capability.state === 'holds' && capability.newestVerdict !== null && state.now.getTime() - Date.parse(capability.newestVerdict.at) <= WEEK,
    ).length,
    open: facts.openEpics.map((epic) => openEpicRow(state, facts, epic)),
    summary: firstSentence(ambition.description),
    decisions: [...below]
      .filter((key) => !state.issues.some((issue) => issue.key === key && isParked(state, issue)))
      .flatMap((key) => openQuestionsOf(state.questions, key))
      .filter((question) => question.level === 'hold').length,
    budget: budgetOf(state, ambition.key),
    childBeyondScope: false,
    shapingStatusId: shaping === undefined ? null : shaping.fromStatusId,
    shapingStatusName: shaping === undefined ? null : nameOf(shaping.fromStatusId),
    startStatusId: start === null ? null : start.id,
    startStatusName: start === null ? null : start.name,
  };
}
