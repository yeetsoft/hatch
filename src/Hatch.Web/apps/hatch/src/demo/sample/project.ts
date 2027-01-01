/* The demo's one project, its columns and its playbooks.

   The columns are Hatch's stock flow, in order: Draft, Breakdown, Backlog, To
   Do, In Progress, In Review, Done. The flags are the ones a fresh board has -
   Backlog is where an express ticket is carried past, a child is pulled from
   and a program's own issues are born; In Progress and In Review count towards
   the work in progress limit; Done is terminal. Names and colours are product
   defaults, not board data. */

import type { IssueType, KnownFailure, Playbook, Project, Status, WipSection } from '../../types';
import { buildPlaybook, buildStatus, PROJECT_ID, PROJECT_KEY } from './build';
import { ago, ahead } from './time';

export const STATUS = { draft: 1, breakdown: 2, backlog: 3, todo: 4, inProgress: 5, inReview: 6, done: 7 } as const;

export const statuses: Status[] = [
  buildStatus({ id: STATUS.draft, name: 'Draft', sortOrder: 10, color: '#8b5cf6' }),
  buildStatus({ id: STATUS.breakdown, name: 'Breakdown', sortOrder: 20, color: '#6b7280' }),
  buildStatus({ id: STATUS.backlog, name: 'Backlog', sortOrder: 30, color: '#6b7280', expressSkips: true, parentPulls: true, agentFiles: true }),
  buildStatus({ id: STATUS.todo, name: 'To Do', sortOrder: 40, color: '#3b82f6' }),
  buildStatus({ id: STATUS.inProgress, name: 'In Progress', sortOrder: 50, color: '#f59e0b', isWip: true }),
  buildStatus({ id: STATUS.inReview, name: 'In Review', sortOrder: 60, color: '#06b6d4', isWip: true }),
  buildStatus({ id: STATUS.done, name: 'Done', sortOrder: 70, color: '#22c55e', isTerminal: true }),
];

/** The WIP section: both flagged columns, a limit on each slice. Chosen so each
    slice reads "room" once the human-work issues are parked aside. */
export const wipSection: WipSection = {
  statusIds: [STATUS.inProgress, STATUS.inReview],
  slices: [
    { types: ['story', 'bug'], limit: 4, perRunner: null, runners: null },
    { types: ['epic'], limit: 2, perRunner: null, runners: null },
  ],
};

export const project: Project = {
  id: PROJECT_ID,
  key: PROJECT_KEY,
  name: 'Comet Café',
  issueCount: 41,
  lastIssueNumber: 40,
  createdAt: ago('45d'),
  color: null,
  icon: null,
  logoUpdatedAt: null,
  repositories: [
    {
      remote: 'https://forge.example.com/comet-cafe/app.git',
      canonical: 'forge.example.com/comet-cafe/app',
      baseBranch: 'main',
      changelog: false,
    },
  ],
  members: [
    { personId: 'person-ada', name: 'Ada Quasar', role: 'owner' },
    { personId: 'person-bo', name: 'Bo Perigee', role: 'approver', awayUntil: ahead('5d') },
    { personId: 'person-cass', name: 'Cass Nebula', role: 'member' },
    { personId: 'person-dev', name: 'Dev Apogee', role: 'member' },
  ],
  canApprove: true,
  canAdminister: true,
  landing: 'pull-request',
  checksRequired: true,
  onePullRequest: true,
  autoHealBugEnabled: true,
  autoHealBugPriority: 'expedited',
  autoHealBugPreApproval: 'none',
  autoHealBugStatusId: null,
  autoHealBugModel: 'sonnet',
  autoHealBugEffort: 'medium',
  repoSourced: false,
  repoSourcedBy: null,
  repoSourcedAt: null,
  bindsTracker: false,
  bindsTrackerBy: null,
  bindsTrackerAt: null,
  runnerTags: ['demo'],
  reflectionCadenceDays: 30,
  reflectionLastPeriodStart: ago('30d'),
  reflectionNextDueAt: ahead('12d'),
  storiesOnEpics: false,
  checkApprovesMerge: false,
  checkApprovesMergeBy: null,
  checkApprovesMergeAt: null,
  screensPitches: true,
  noCodeCloses: false,
  noCodeClosesBy: null,
  noCodeClosesAt: null,
  runnersWorkContributions: false,
  runnersWorkContributionsBy: null,
  runnersWorkContributionsAt: null,
  filesContributions: false,
  filesContributionsBy: null,
  filesContributionsAt: null,
  allowsUnsignedCommits: true,
  allowsUnsignedCommitsBy: null,
  allowsUnsignedCommitsAt: null,
  filesSecondTryTickets: true,
  filesSecondTryTicketsBy: null,
  filesSecondTryTicketsAt: null,
  keysPickModels: true,
  keysPickModelsBy: 'Ada Quasar',
  keysPickModelsAt: ago('6d'),
  questionClockEasyMinutes: 60,
  questionClockHardMinutes: 1440,
  questionClockLevel: 'build',
  questionClockHardLevel: 'build',
  questionClockAwayEasyMinutes: 240,
  questionClockAwayHardMinutes: 4320,
  questionClockBy: 'Ada Quasar',
  questionClockAt: ago('6d'),
  onePullRequestPolicy: 'optional',
  onePullRequestPolicyBy: null,
  onePullRequestPolicyAt: null,
  priority: 'normal',
  priorityBy: null,
  priorityAt: null,
};

const NAME: Record<number, string> = Object.fromEntries(statuses.map((s) => [s.id, s.name]));

function playbook(id: number, from: number, to: number, types: IssueType[], prompt: string, extra: Partial<Playbook> = {}): Playbook {
  return buildPlaybook({ id, fromStatusId: from, fromStatusName: NAME[from], toStatusId: to, toStatusName: NAME[to], types, prompt, ...extra });
}

export const playbooks: Playbook[] = [
  playbook(
    1,
    STATUS.breakdown,
    STATUS.backlog,
    [],
    'Read the draft and write a Specification for it: who gets what, and how somebody else could check it is done. If it is an epic, file its stories. If it is a story, file its tasks. Keep each title to a handful of words.',
    { effort: 'high' },
  ),
  playbook(
    2,
    STATUS.todo,
    STATUS.inProgress,
    ['work', 'story', 'task', 'bug'],
    'Read the ticket and anything it depends on. Check each acceptance criterion against the code as it stands, and write the plan into the Specification. Change no code in this step.',
    { shape: 'leaf' },
  ),
  playbook(
    3,
    STATUS.todo,
    STATUS.inProgress,
    ['epic'],
    'Read the epic and its stories. Say in the Specification what order they land in, and record each ordering with a dependency. Change no code in this step.',
    { shape: 'parent', effort: 'high' },
  ),
  playbook(
    4,
    STATUS.inProgress,
    STATUS.inReview,
    ['work', 'story', 'task', 'bug'],
    'Do the work the Specification plans. Build and test before you push. Open a pull request, comment the summary a reviewer needs, and move the ticket to review.',
    { model: 'opus', effort: 'high', budget: 4, maxRunSeconds: 5400 },
  ),
  playbook(
    5,
    STATUS.inReview,
    STATUS.inReview,
    [],
    'Step in only when the branch no longer merges with the trunk or its build has failed. Fix that on the branch. Leave a passing, running or unread build alone.',
    { isCheck: true, effort: 'low' },
  ),
  playbook(
    6,
    STATUS.backlog,
    STATUS.todo,
    ['ambition'],
    'Shape the ambition: tighten its title, write its Specification, and list the capabilities that would show it is real. Edit nothing in the tree.',
    { shapesAmbition: true, model: 'opus' },
  ),
  playbook(
    7,
    STATUS.breakdown,
    STATUS.backlog,
    [],
    'Read the ticket and what it waits on. Keep what can be finished now, park what cannot, and write each half as a whole Specification. Write no code and move nothing.',
    { splits: true, shape: 'leaf', effort: 'high', deniedTools: ['Edit', 'NotebookEdit'] },
  ),
];

/** The failures the project already has: one confirmed lately, one gone stale, one retired. */
export const knownFailures: KnownFailure[] = [
  {
    id: 1,
    name: 'Espresso.GrindSettingTests',
    summary: 'Fails on a cold build agent when the grinder simulator has not warmed up. It passes on a second run.',
    where: 'tests/espresso',
    evidence: 'Failed on builds 212 and 215, passed on retry, in files no change touched.',
    confirmedBy: 'Ada Quasar',
    confirmedAt: ago('3d'),
    retiredBy: null,
    retiredAt: null,
    retiredNote: null,
  },
  {
    id: 2,
    name: 'Menu.PrintLayoutSnapshot',
    summary: 'The printed menu snapshot differs by one pixel on the agent that has a different font set.',
    where: null,
    evidence: 'Seen on builds 140 to 151 and nowhere else.',
    confirmedBy: 'Bo Perigee',
    confirmedAt: ago('120d'),
    retiredBy: null,
    retiredAt: null,
    retiredNote: null,
  },
  {
    id: 3,
    name: 'Orders.QueueDrainTimeout',
    summary: 'The order queue test timed out when the staging clock drifted.',
    where: 'tests/orders',
    evidence: 'Builds 180 and 183 failed in the same step.',
    confirmedBy: 'Cass Nebula',
    confirmedAt: ago('60d'),
    retiredBy: 'Ada Quasar',
    retiredAt: ago('9d'),
    retiredNote: 'The clock is pinned now.',
  },
];
