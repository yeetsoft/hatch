/* The demo's frozen sample: one invented project, Comet Café, with its people,
   columns, tickets, history, runners, playbooks and the rest.

   It holds source facts only. The board's cards, the rollups, the plan and the
   reports are worked out from it by whatever reads it. Every date in it is a
   marker from `time.ts`; `resolveSample(sample, new Date())` turns them into
   real dates when the page loads. Nothing here is real: the people, the
   machines, the addresses and the prose are all made up, and a test says so. */

import type {
  Capability,
  Comment,
  Dream,
  Issue,
  IssueEvent,
  KnownFailure,
  LinkedTodo,
  List,
  Me,
  Person,
  Playbook,
  Project,
  Question,
  Runner,
  Status,
  WorkLog,
} from '../../types';
import { buildComments, buildQuestions } from './activity';
import { buildIssues } from './build';
import { eventSeeds } from './events';
import { capabilities, dreams, lists, todos } from './extras';
import { issuesFirst } from './issues';
import { issuesLater } from './issues-later';
import { me, people } from './people';
import { knownFailures, playbooks, project, statuses } from './project';
import { runners } from './runners';
import { usage, type RunnerUsage } from './usage';
import { buildSampleWorkLogs } from './work-log';

export { ago, ahead, resolveSample } from './time';

export interface DemoSample {
  /** Who the demo signs in as. */
  me: Me;
  project: Project;
  /** The project's known failures, active and retired, newest confirmed first. */
  knownFailures: KnownFailure[];
  people: Person[];
  /** The columns, in board order. */
  statuses: Status[];
  /** Every issue, in key order. */
  issues: Issue[];
  /** By issue key, oldest first. A question is among them, as a comment. */
  comments: Record<string, Comment[]>;
  /** By issue key, newest first, as the API answers them. */
  events: Record<string, IssueEvent[]>;
  questions: Question[];
  /** By issue key. `totals` is the issue's whole subtree, `entries` its own sessions. */
  workLogs: Record<string, WorkLog>;
  runners: Runner[];
  playbooks: Playbook[];
  dreams: Dream[];
  /** By the key of the ambition they belong to. */
  capabilities: Record<string, Capability[]>;
  lists: List[];
  /** Every to-do on every list. An issue carries the ones tied to it as `todos`. */
  todos: LinkedTodo[];
  /** What each runner last said about its account's headroom, by runner name. */
  usage: Record<string, RunnerUsage>;
}

const built = buildIssues([...issuesFirst, ...issuesLater], eventSeeds);
const comments = buildComments();

export const sample: DemoSample = {
  me,
  project,
  knownFailures,
  people,
  statuses,
  issues: built.issues,
  comments,
  events: built.events,
  questions: buildQuestions(built.issues, comments),
  workLogs: buildSampleWorkLogs(built.issues),
  runners,
  playbooks,
  dreams,
  capabilities,
  lists,
  todos,
  usage,
};
