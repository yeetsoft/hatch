/* Builders for the demo's sample.

   Each one holds a complete default object, typed `Omit<Shape, 'the fields an
   author always writes'>`, so a field added to `types.ts` that is not defaulted
   here breaks the build at this line and not on a visitor's screen. An author
   writes only what differs from the default, and the builder spreads the two. */

import type {
  Issue,
  IssueEvent,
  IssueEventKind,
  Person,
  Playbook,
  Runner,
  Status,
  WorkLog,
  WorkLogEntry,
  WorkLogTotals,
} from '../../types';
import { ago, offsetMs } from './time';

/** The one project in the sample. Its row is in `project.ts`. */
export const PROJECT_ID = 1;
export const PROJECT_KEY = 'CAFE';

// ---- Issues ----

type IssueAlways = 'key' | 'type' | 'title' | 'statusId';

/** What an author writes for an issue. `childKeys` and `dependentKeys` are left
    out on purpose: the builder reads them off `parentKey` and `dependsOnKeys`. */
export type IssueSeed = Pick<Issue, IssueAlways> &
  Partial<Omit<Issue, IssueAlways | 'childKeys' | 'dependentKeys' | 'rank'>>;

const ISSUE_DEFAULTS: Omit<Issue, IssueAlways> = {
  projectId: PROJECT_ID,
  projectKey: PROJECT_KEY,
  description: '',
  specification: '',
  rank: 0,
  parentKey: null,
  childKeys: [],
  dependsOnKeys: [],
  dependentKeys: [],
  readyAt: null,
  dueAt: null,
  pullRequestUrl: null,
  modelOverride: null,
  effortOverride: null,
  planningModel: null,
  planningEffort: null,
  planningPickBy: null,
  codingModel: null,
  codingEffort: null,
  codingPickBy: null,
  assignee: null,
  createdBy: 'Ada Quasar',
  createdAt: ago('12d'),
  updatedAt: ago('1d'),
  claim: null,
  expedited: false,
  priority: 'normal',
  priorityOwn: 'inherit',
  priorityFrom: null,
  express: false,
  preApproval: 'none',
  preApprovalOwn: 'inherit',
  preApprovalFrom: null,
  localModel: 'none',
  localModelOwn: 'none',
  localModelFrom: null,
  humanWork: 'inherit',
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  design: false,
  designedAt: null,
  designDoneAt: null,
  runnerTags: [],
  runnerTagsOwn: [],
  runnerTagsFrom: [],
  dangerousOwn: null,
  dangerous: null,
  dangerousFrom: null,
  omittedRunnersOwn: [],
  omittedRunners: [],
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  onePrEnforced: false,
  releaseNote: null,
  stalledAt: null,
  stalledWhy: null,
  held: false,
  stallResumeSeconds: 900,
  mergeChecks: [],
  wipLimit: null,
  descriptionWrittenBy: null,
  specificationWrittenBy: null,
  descriptionWrittenByKind: null,
  specificationWrittenByKind: null,
};

/** A new issue with every field at its default, for a write that makes one at
    run time. Spreading the defaults here, and not in the caller, is what makes
    a field added to `Issue` break the build in this file. */
export function blankIssue(seed: Pick<Issue, IssueAlways> & Partial<Omit<Issue, IssueAlways>>): Issue {
  // A copy, so the lists a new issue starts with are its own.
  return { ...structuredClone(ISSUE_DEFAULTS), ...seed };
}

/** One event an author writes. The builder numbers it and keeps it with its issue. */
export interface EventSeed {
  key: string;
  actor: string;
  kind: IssueEventKind;
  at: string;
  payload?: IssueEvent['payload'];
}

export interface BuiltIssues {
  issues: Issue[];
  /** By issue key, newest first, as the API answers them. */
  events: Record<string, IssueEvent[]>;
}

/** Issues in board order, each ranked by its place in the list. An issue's
    children and dependents are read off the edges the others declare; its
    events are the `created` one and the authored ones, put in time order. */
export function buildIssues(seeds: IssueSeed[], authored: EventSeed[]): BuiltIssues {
  const issues: Issue[] = seeds.map((seed, index) => ({
    ...ISSUE_DEFAULTS,
    ...seed,
    rank: (index + 1) * 10,
    // A dangerous flag is the issue's own unless it says it came from above.
    dangerousOwn: seed.dangerousOwn ?? seed.dangerous ?? null,
  }));

  for (const issue of issues) {
    issue.childKeys = issues.filter((other) => other.parentKey === issue.key).map((other) => other.key);
    issue.dependentKeys = issues.filter((other) => other.dependsOnKeys.includes(issue.key)).map((other) => other.key);
  }

  const authoredBy: Record<string, Omit<IssueEvent, 'id'>[]> = {};
  for (const issue of issues) {
    authoredBy[issue.key] = [
      { actor: issue.createdBy, kind: 'created', payload: { type: issue.type, title: issue.title }, at: issue.createdAt },
    ];
  }
  for (const seed of authored) {
    const list = authoredBy[seed.key];
    if (list === undefined) throw new Error(`An event names ${seed.key}, which is not in the sample.`);
    list.push({ actor: seed.actor, kind: seed.kind, payload: seed.payload ?? null, at: seed.at });
  }

  // Oldest first while the numbers go out, so a later id is a later event; then
  // newest first, as the API answers.
  let nextId = 1;
  const events: Record<string, IssueEvent[]> = {};
  for (const issue of issues) {
    const sorted = [...authoredBy[issue.key]].sort((a, b) => offsetMs(a.at) - offsetMs(b.at));
    events[issue.key] = sorted.map((event) => ({ ...event, id: nextId++ })).reverse();
  }

  return { issues, events };
}

// ---- Runners ----

type RunnerAlways = 'name' | 'where' | 'host' | 'lastSeenAt';
export type RunnerSeed = Pick<Runner, RunnerAlways> & Partial<Omit<Runner, RunnerAlways>>;

const RUNNER_DEFAULTS: Omit<Runner, RunnerAlways> = {
  kind: 'loop',
  firstSeenAt: ago('30d'),
  claimKey: null,
  claimStatus: null,
  line: null,
  lineAt: null,
  state: 'running',
  under: null,
  repositories: ['forge.example.com/comet-cafe/app'],
  tags: ['demo'],
  projects: [],
  refusesDangerous: true,
  models: ['sonnet', 'opus'],
  has: ['git', 'node'],
  drives: [],
  clones: true,
  mine: false,
  agent: 'claude',
  maxRuns: null,
  maxSpend: null,
  maxTokens: null,
  maxTokensPerHour: null,
  maxTokensSource: 'none',
  maxTokensPerHourSource: 'none',
  tokensUsed: null,
  tokensLastHour: null,
  throttledUntil: null,
  untilAt: null,
  goneAfterSeconds: 600,
  exhaustedUntil: null,
  for: 'Ada Quasar',
  canControl: true,
  yours: true,
  runs: null,
  spent: null,
  order: null,
  revision: 'c0ffee1',
  sequence: 412,
  builtAt: ago('2d'),
  boardDrift: 'Current',
  sourceDrift: 'Current',
  launcherBehind: false,
  refusedModels: [],
  hold: [],
};

export function buildRunner(seed: RunnerSeed): Runner {
  // A runner is a key: the Runners page lists only those that have one.
  return { ...RUNNER_DEFAULTS, apiKeyId: `key-${seed.name.toLowerCase()}`, ...seed };
}

// ---- People ----

type PersonAlways = 'id' | 'name' | 'email';
export type PersonSeed = Pick<Person, PersonAlways> & Partial<Omit<Person, PersonAlways>>;

const PERSON_DEFAULTS: Omit<Person, PersonAlways> = {
  role: 'user',
  createdAt: ago('60d'),
  updatedAt: ago('9d'),
  photoUpdatedAt: null,
  sessionCount: 1,
  provider: 'example',
  lastSignInAt: ago('2d'),
};

export function buildPerson(seed: PersonSeed): Person {
  return { ...PERSON_DEFAULTS, ...seed };
}

// ---- Columns ----

type StatusAlways = 'id' | 'name' | 'sortOrder' | 'color';
export type StatusSeed = Pick<Status, StatusAlways> & Partial<Omit<Status, StatusAlways>>;

const STATUS_DEFAULTS: Omit<Status, StatusAlways> = {
  isTerminal: false,
  isDeferred: false,
  isWip: false,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
};

export function buildStatus(seed: StatusSeed): Status {
  return { ...STATUS_DEFAULTS, ...seed };
}

// ---- Playbooks ----

type PlaybookAlways = 'id' | 'fromStatusId' | 'fromStatusName' | 'toStatusId' | 'toStatusName' | 'prompt';
export type PlaybookSeed = Pick<Playbook, PlaybookAlways> & Partial<Omit<Playbook, PlaybookAlways>>;

const PLAYBOOK_DEFAULTS: Omit<Playbook, PlaybookAlways> = {
  types: [],
  shape: 'any',
  defaultPrompt: null,
  model: 'sonnet',
  effort: 'medium',
  budget: null,
  briefLimit: null,
  deniedTools: [],
  isCheck: false,
  answersQuestions: false,
  worksOutChanges: false,
  shapesAmbition: false,
  designs: false, splits: false,
  quietLimitSeconds: null,
  unreachableReason: null,
  maxRunSeconds: null,
  localModel: null,
  updatedAt: ago('20d'),
  projectId: PROJECT_ID,
  projectKey: PROJECT_KEY,
  projectName: 'Comet Café',
};

export function buildPlaybook(seed: PlaybookSeed): Playbook {
  return { ...PLAYBOOK_DEFAULTS, ...seed };
}

// ---- Work log ----

type WorkLogAlways = 'startedAt' | 'endedAt' | 'durationMs' | 'title' | 'summary';
export type WorkLogEntrySeed = Pick<WorkLogEntry, WorkLogAlways> & Partial<Omit<WorkLogEntry, WorkLogAlways | 'id' | 'sessionId'>>;

const WORK_LOG_DEFAULTS: Omit<WorkLogEntry, WorkLogAlways | 'id' | 'sessionId'> = {
  agent: 'claude',
  described: true,
  isError: false,
  outcome: 'worked',
  reason: null,
  turns: 24,
  costUsd: 0,
  inputTokens: 0,
  outputTokens: 0,
  cacheCreationTokens: 0,
  cacheReadTokens: 0,
  totalTokens: 0,
  models: [],
  requests: null,
  peakContextTokens: null,
  promptChars: null,
  playbookSource: null,
  playbookFileTrunk: null,
  playbookFileSha: null,
  playbookFileHash: null,
  playbookKey: null,
  playbookFromStatusId: null,
  playbookToStatusId: null,
  issueType: null,
  playbookModel: 'sonnet',
  playbookEffort: 'medium',
  modelFrom: null, effortFrom: null,
  rowModel: null, rowEffort: null, pickSide: null, pickBy: null,
  dispatchModel: 'sonnet',
  modelPlacement: 'cloud',
  modelDigest: null,
  reads: [],
};

/** One session, numbered, with its total tokens and its one model's use summed
    from the four counts, so nothing an author wrote can disagree with them. */
export function buildWorkLogEntry(id: number, seed: WorkLogEntrySeed): WorkLogEntry {
  const merged = { ...WORK_LOG_DEFAULTS, ...seed };
  const totalTokens = merged.inputTokens + merged.outputTokens + merged.cacheCreationTokens + merged.cacheReadTokens;
  return {
    ...merged,
    id,
    sessionId: `demo-session-${String(id).padStart(4, '0')}`,
    totalTokens,
    models: [
      {
        model: merged.dispatchModel ?? 'sonnet',
        inputTokens: merged.inputTokens,
        outputTokens: merged.outputTokens,
        cacheCreationTokens: merged.cacheCreationTokens,
        cacheReadTokens: merged.cacheReadTokens,
        costUsd: merged.costUsd,
      },
    ],
  };
}

function emptyTotals(): WorkLogTotals {
  return {
    sessions: 0,
    errors: 0,
    inputTokens: 0,
    outputTokens: 0,
    cacheCreationTokens: 0,
    cacheReadTokens: 0,
    totalTokens: 0,
    costUsd: 0,
    unpricedSessions: 0,
    durationMs: 0,
  };
}

function addEntries(entries: WorkLogEntry[]): WorkLogTotals {
  const totals = emptyTotals();
  for (const entry of entries) {
    totals.sessions += 1;
    totals.errors += entry.isError ? 1 : 0;
    totals.inputTokens += entry.inputTokens;
    totals.outputTokens += entry.outputTokens;
    totals.cacheCreationTokens += entry.cacheCreationTokens;
    totals.cacheReadTokens += entry.cacheReadTokens;
    totals.totalTokens += entry.totalTokens;
    totals.costUsd += entry.costUsd ?? 0;
    totals.unpricedSessions += entry.costUsd === null ? 1 : 0;
    totals.durationMs += entry.durationMs;
  }
  totals.costUsd = Math.round(totals.costUsd * 100) / 100;
  return totals;
}

/** A work log for every issue that has sessions of its own or beneath it.
    `own` counts the issue's sessions; `totals` counts its whole subtree, which
    is why an epic with none of its own can still show a spend. */
export function buildWorkLogs(entriesByKey: Record<string, WorkLogEntry[]>, issues: Issue[]): Record<string, WorkLog> {
  const parentOf = new Map(issues.map((issue) => [issue.key, issue.parentKey]));
  const subtree: Record<string, WorkLogEntry[]> = {};
  for (const [key, entries] of Object.entries(entriesByKey)) {
    let at: string | null | undefined = key;
    while (at !== null && at !== undefined) {
      (subtree[at] ??= []).push(...entries);
      at = parentOf.get(at);
    }
  }
  const logs: Record<string, WorkLog> = {};
  for (const key of Object.keys(subtree)) {
    const own = entriesByKey[key] ?? [];
    logs[key] = {
      key,
      totals: addEntries(subtree[key]),
      own: addEntries(own),
      entries: [...own].sort((a, b) => b.id - a.id),
    };
  }
  return logs;
}
