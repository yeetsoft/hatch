/* A small state built by hand for the read tests: four columns, a few issues,
   and nothing else, so the numbers a test expects can be counted on one hand.
   The sample is the demo's data; this is what proves the arithmetic. */

import type { Issue, Question, WorkLogEntry } from '../../../types';
import { buildIssues, buildStatus, buildWorkLogEntry, buildWorkLogs, type IssueSeed, type WorkLogEntrySeed } from '../../sample/build';
import { resolveSample } from '../../sample';
import { dispatch } from '../router';
import { routes } from '../routes';
import { createDemoState, type DemoState } from '../state';

export const NOW = new Date('2031-03-14T09:30:00Z');
export const MINUTE = 60_000;
export const HOUR = 60 * MINUTE;
export const DAY = 24 * HOUR;

/** The four columns, left to right. */
export const COLUMN = { todo: 1, doing: 2, review: 3, done: 4 } as const;

/** The instant `ms` before `NOW`, as the API writes it. */
export function before(ms: number): string {
  return new Date(NOW.getTime() - ms).toISOString();
}

/** The demo's state with everything taken out but the people, the project and four columns. */
export function blankState(): DemoState {
  const base = createDemoState(NOW);
  const color = base.statuses[0].color;
  return {
    ...base,
    statuses: [
      buildStatus({ id: COLUMN.todo, name: 'To Do', sortOrder: 10, color }),
      buildStatus({ id: COLUMN.doing, name: 'Doing', sortOrder: 20, color }),
      buildStatus({ id: COLUMN.review, name: 'Review', sortOrder: 30, color }),
      buildStatus({ id: COLUMN.done, name: 'Done', sortOrder: 40, color, isTerminal: true }),
    ],
    issues: [],
    comments: {},
    events: {},
    questions: [],
    workLogs: {},
    runners: [],
    playbooks: [],
    dreams: [],
    capabilities: {},
    todos: [],
    usage: {},
  };
}

/** Issues from seeds, in the order given, with their markers turned into dates. */
export function issuesOf(seeds: IssueSeed[]): Issue[] {
  return resolveSample(buildIssues(seeds, []).issues, NOW);
}

/** An open question on `issueKey`, asked `agoMs` before now. */
export function questionOf(id: number, issueKey: string, agoMs: number, level: Question['level'] = 'hold'): Question {
  return {
    id,
    issueKey,
    issueTitle: issueKey,
    body: `Question ${id}`,
    askedBy: 'Pipette',
    askedAt: before(agoMs),
    options: null,
    answers: [],
    level,
    lookBack: false,
  };
}

/** A session that ended `endedAgo` before now and lasted `minutes`. */
export function sessionOf(id: number, endedAgo: number, minutes: number, seed: Partial<WorkLogEntrySeed> = {}): WorkLogEntry {
  return buildWorkLogEntry(id, {
    startedAt: before(endedAgo + minutes * MINUTE),
    endedAt: before(endedAgo),
    durationMs: minutes * MINUTE,
    title: `Session ${id}`,
    summary: null,
    inputTokens: minutes * 100,
    outputTokens: minutes * 10,
    costUsd: minutes / 10,
    ...seed,
  });
}

/** A state with these sessions, each filed under the issue named beside it. */
export function withSessions(state: DemoState, sessions: [key: string, entry: WorkLogEntry][]): DemoState {
  const byKey: Record<string, WorkLogEntry[]> = {};
  for (const [key, entry] of sessions) (byKey[key] ??= []).push(entry);
  return { ...state, workLogs: buildWorkLogs(byKey, state.issues) };
}

/** What the backend answers to a GET of `path` over `state`: the status, and the body where it has one. */
export async function readFrom<T>(state: DemoState, path: string): Promise<{ status: number; body: T }> {
  const [pattern, query] = path.split('?');
  const res = dispatch(routes, 'GET', pattern, new URLSearchParams(query ?? ''), state);
  const text = await res.text();
  const body: T = text === '' ? JSON.parse('null') : JSON.parse(text);
  return { status: res.status, body };
}
