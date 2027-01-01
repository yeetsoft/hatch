/* The wire shapes, mirroring src/Hatch.Contracts/Dtos.cs.

   Hand-written rather than generated, like every other hand-written mirror in
   this app (lib/activity.ts, lib/attention.ts, and the rest). The one rule
   that keeps that honest: a field added there and not here is invisible, so
   these records are the place to look first when a value arrives undefined. */

import type { PreApprovalOwn } from './lib/preApproval';
import type { PriorityOwn } from './lib/priority';

/** Whether a ticket's work must land in one pull request. See OnePullRequestPolicies (Hatch.Contracts). */
export type OnePullRequestPolicy = 'optional' | 'enforced';

/** How much a project matters to the loop. See ProjectPriorities (Hatch.Contracts). */
export type ProjectPriority = 'paused' | 'low' | 'normal' | 'expedited';

export type IssueType = 'ambition' | 'epic' | 'reflection' | 'brainstorm' | 'screening' | 'shaping' | 'work' | 'story' | 'task' | 'bug';

/** The ten types, in the order a picker offers them. Mirrors EfHatchIssue.BoardTypes. The
    server has an eleventh, the todo, which is added to a list and is never filed, retyped or
    picked on the board - so it is in no type here, and no picker offers it. */
export const ISSUE_TYPES: IssueType[] = ['work', 'ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'story', 'task', 'bug'];

/** Whether an issue runs its children at once, and so carries a limit on them -
    mirrors IssueTypeKinds.RunsChildren. A work ticket does only when it has
    children. */
export function runsChildren(type: IssueType, hasChildren: boolean): boolean {
  return type === 'ambition' || type === 'epic' || type === 'reflection' || (type === 'work' && hasChildren);
}

/** Which parents each type may take - mirrors EfHatchIssue.LegalParentTypes.
    Duplicated here to filter the parent picker; the server is still the one
    that decides, and a disagreement shows up as a refusal with a reason. */
export const LEGAL_PARENT_TYPES: Record<IssueType, IssueType[]> = {
  ambition: [],
  brainstorm: [],
  screening: [],
  shaping: [],
  work: ['work', 'epic', 'reflection'],
  epic: ['epic', 'reflection', 'ambition'],
  reflection: ['epic'],
  story: ['work', 'epic', 'reflection'],
  task: ['work', 'story', 'bug', 'epic', 'reflection'],
  bug: ['work', 'epic', 'story', 'reflection'],
};

/** A stored file: `/api/attachments/{id}` serves it. */
export interface Attachment {
  id: string;
  fileName: string;
  contentType: string;
  size: number;
  createdAt: string;
}

/** A project's merge train's own last driver act, stored by the board when it happens.
    Mirrors ProjectTrainActDto. `act` is one of `merged`, `brought-current`, `pushed-back`,
    `opened-pull-request`, `landed`; a word this build does not know reads as a plain act. */
export interface ProjectTrainAct {
  runner: string;
  act: string;
  issueKey: string | null;
  at: string;
  elected: boolean;
  offElectionSince: string | null;
}

/** One train a runner last acted on, read from the runner's side. Mirrors RunnerActedOnDto. */
export interface RunnerActedOn {
  project: string;
  act: string;
  issueKey: string | null;
  at: string;
}

export interface Project {
  /** This project's merge train's last driver act, or null/absent where nobody has acted. See ProjectDto.TrainDriver. */
  trainDriver?: ProjectTrainAct | null;
  id: number;
  key: string;
  name: string;
  issueCount: number;
  /** The highest issue number this project has handed out, or 0 for none. Never
      lowered when an issue is deleted. See ProjectDto.LastIssueNumber. */
  lastIssueNumber: number;
  createdAt: string;
  color: string | null;
  icon: string | null;
  logoUpdatedAt: string | null;
  repositories: ProjectRepository[];
  members: ProjectMember[];
  canApprove: boolean;
  canAdminister: boolean;
  /** What the project is. Absent from a server that predates it, which reads as a board. See ProjectDto.Kind. */
  kind?: 'board' | 'list';
  landing: 'pull-request' | 'trunk';
  checksRequired: boolean;
  /** Whether the merge train brings a branch current with the trunk before merging it. Absent from a
      server that predates it, which reads as on. See ProjectDto.UpdateBeforeMerge. */
  updateBeforeMerge?: boolean;
  /** Whether runners may read this project's pitches from outside. Absent from a server that predates it,
      which reads as on. See ProjectDto.ScreensPitches. */
  screensPitches?: boolean;
  /** How many shaping tickets this project may file a day, 1 to 100. Absent from a server that
      predates it, which reads as 5. See ProjectDto.ShapingDailyLimit. */
  shapingDailyLimit?: number;
  /** How many of this project's areas climb at once, 1 to 100. Absent from a server that predates it,
      which reads as 3. See ProjectDto.AreasClimbingAtOnce. */
  areasClimbingAtOnce?: number;
  /** How many pitches a day an agent's yes may start, 0 to 100. Absent from a server that predates it,
      which reads as 0. See ProjectDto.AgentAllowancePerDay. */
  agentAllowancePerDay?: number;
  /** The name of the owner who set it, or null where nobody has or that person no longer owns the project. */
  agentAllowanceSetBy?: string | null;
  /** True where whoever set the allowance no longer owns the project, so it holds nothing until an owner sets it again. */
  agentAllowanceHoldsNothing?: boolean;
  /** How many decisions this project may owe a person at once, or null for no limit. Absent from a
      server that predates it. See ProjectDto.DecisionsLimit. */
  decisionsLimit?: number | null;
  /** Who last changed decisionsLimit, a clear included, or null until the first write. See ProjectDto.DecisionsLimitBy. */
  decisionsLimitBy?: string | null;
  /** When decisionsLimit was last changed on this project, or null until the first write. See ProjectDto.DecisionsLimitAt. */
  decisionsLimitAt?: string | null;
  /** How many decisions the project owes right now. Null unless it has a limit; only the project list fills it. See ProjectDto.DecisionsOwed. */
  decisionsOwed?: number | null;
  /** How many minutes an easy question waits before the board settles it, or null where it never does. See ProjectDto.QuestionClockEasyMinutes. */
  questionClockEasyMinutes?: number | null;
  /** How many minutes a hard question waits before the board settles it, or null where it never does. See ProjectDto.QuestionClockHardMinutes. */
  questionClockHardMinutes?: number | null;
  /** How many minutes an easy question waits while every owner is away, or null where the usual wait applies. See ProjectDto.QuestionClockAwayEasyMinutes. */
  questionClockAwayEasyMinutes?: number | null;
  /** How many minutes a hard question waits while every owner is away, or null where the usual wait applies. See ProjectDto.QuestionClockAwayHardMinutes. */
  questionClockAwayHardMinutes?: number | null;
  /** The level an easy question settles to, 'build' or 'merge', or null where every wait is null. See ProjectDto.QuestionClockLevel. */
  questionClockLevel?: 'build' | 'merge' | null;
  /** The level a hard question settles to, 'build' or 'merge', or null where questionClockLevel is. See ProjectDto.QuestionClockHardLevel. */
  questionClockHardLevel?: 'build' | 'merge' | null;
  /** Who last changed the question clock, a clear included, or null until the first write. See ProjectDto.QuestionClockBy. */
  questionClockBy?: string | null;
  /** When the question clock was last changed, or null until the first write. See ProjectDto.QuestionClockAt. */
  questionClockAt?: string | null;
  /** The project's default for whether a story's tasks share the story's branch
      and one pull request. See ProjectDto.OnePullRequest. */
  onePullRequest: boolean;
  /** Whether a trunk failure files a bug at all. See ProjectDto.AutoHealBugEnabled. */
  autoHealBugEnabled: boolean;
  /** The priority a trunk-failure bug is filed at. */
  autoHealBugPriority: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused';
  /** The pre-approval level a trunk-failure bug is born at. */
  autoHealBugPreApproval: 'none' | 'express' | 'preapproved';
  /** The column a trunk-failure bug is born in, or null to track the column
      that feeds implementation. */
  autoHealBugStatusId: number | null;
  /** The model a trunk-failure bug is filed to run on. One of PLAYBOOK_MODELS, or a pinned id. */
  autoHealBugModel: string;
  /** The thinking budget a trunk-failure bug is filed to run at. One of PLAYBOOK_EFFORTS. */
  autoHealBugEffort: string;
  /** Whether this project's playbooks are sourced from its repository rather
      than written on the board. See ProjectDto.RepoSourced. */
  repoSourced: boolean;
  /** Who last set repoSourced, or null until the first write. */
  repoSourcedBy: string | null;
  /** When repoSourced was last set, or null until the first write. */
  repoSourcedAt: string | null;
  /** Whether this project binds the tracker's own repository; at most one
      project does. See ProjectDto.BindsTracker. */
  bindsTracker: boolean;
  /** Who last changed bindsTracker on this project, or null until the first write. */
  bindsTrackerBy: string | null;
  /** When bindsTracker was last changed on this project, or null until the first write. */
  bindsTrackerAt: string | null;
  /** Which runners may be handed this project's work, normalised - trimmed,
      lower-cased, deduplicated; empty means any runner. Absent from a
      project that predates it. See ProjectDto.RunnerTags. */
  runnerTags?: string[];
  /** Days between the reflections this project files by itself, or null for
      never. See ProjectDto.ReflectionCadenceDays. */
  reflectionCadenceDays: number | null;
  /** The fewest epics the feed keeps waiting, or null for no feed. Absent reads as off. See ProjectDto.FeedFloor. */
  feedFloor?: number | null;
  /** How many ideas one feed asks for. Absent reads as 10. See ProjectDto.FeedBatchSize. */
  feedBatchSize?: number;
  /** The columns the feed counts, sorted. Absent reads as none. See ProjectDto.FeedColumnIds. */
  feedColumnIds?: number[];
  /** What the feed is told to file about. Absent reads as blank. See ProjectDto.FeedBrief. */
  feedBrief?: string;
  /** How many brainstorms a day the feed may start. Absent reads as 1. See ProjectDto.FeedDailyLimit. */
  feedDailyLimit?: number;
  /** Where the last reflection's period began, or null before the first. */
  reflectionLastPeriodStart: string | null;
  /** When the next reflection falls due, or null while the cadence is off. */
  reflectionNextDueAt: string | null;
  /** Whether the board draws stories inside their epic's card, not as cards of their own. See ProjectDto.StoriesOnEpics. */
  storiesOnEpics: boolean;
  /** Whether a green check on a pull request counts as approval to merge it. See ProjectDto.CheckApprovesMerge. */
  checkApprovesMerge: boolean;
  /** Who last changed checkApprovesMerge, or null until the first write. */
  checkApprovesMergeBy: string | null;
  /** When checkApprovesMerge was last changed on this project, or null until the first write. */
  checkApprovesMergeAt: string | null;
  /** Whether a ticket that declared it finished with no code is carried from review to Done with no person. See ProjectDto.NoCodeCloses. */
  noCodeCloses: boolean;
  /** Who last changed noCodeCloses, or null until the first write. */
  noCodeClosesBy: string | null;
  /** When noCodeCloses was last changed on this project, or null until the first write. */
  noCodeClosesAt: string | null;
  /** Whether runners work a contribution's branch - resolving its conflicts and fixing its build - or leave it to a person. See ProjectDto.RunnersWorkContributions. */
  runnersWorkContributions: boolean;
  /** Who last changed runnersWorkContributions, or null until the first write. */
  runnersWorkContributionsBy: string | null;
  /** When runnersWorkContributions was last changed on this project, or null until the first write. */
  runnersWorkContributionsAt: string | null;
  /** Whether this project's outside pull requests are filed as contributions on the board. See ProjectDto.FilesContributions. */
  filesContributions: boolean;
  /** Who last changed filesContributions, or null until the first write. */
  filesContributionsBy: string | null;
  /** When filesContributions was last changed on this project, or null until the first write. */
  filesContributionsAt: string | null;
  /** Whether this project allows commits that are not signed. On until an owner says otherwise. See ProjectDto.AllowsUnsignedCommits. */
  allowsUnsignedCommits: boolean;
  /** Who last changed allowsUnsignedCommits, or null until the first write. */
  allowsUnsignedCommitsBy: string | null;
  /** When allowsUnsignedCommits was last changed on this project, or null until the first write. */
  allowsUnsignedCommitsAt: string | null;
  /** Whether the board files a bug for a test that keeps needing a second try. On until an owner says otherwise. See ProjectDto.FilesSecondTryTickets. */
  filesSecondTryTickets: boolean;
  /** Who last changed filesSecondTryTickets, or null until the first write. */
  filesSecondTryTicketsBy: string | null;
  /** When filesSecondTryTickets was last changed on this project, or null until the first write. */
  filesSecondTryTicketsAt: string | null;
  /** Whether an API key may set an issue's picks here, only where there is none or lower. On by default, and an owner can turn it off. */
  keysPickModels: boolean;
  /** Who last changed keysPickModels, or null until the first write. */
  keysPickModelsBy: string | null;
  /** When keysPickModels was last changed on this project, or null until the first write. */
  keysPickModelsAt: string | null;
  /** Whether a ticket's work must land in one pull request, or may land in several. See ProjectDto.OnePullRequestPolicy. */
  onePullRequestPolicy: OnePullRequestPolicy;
  /** Who last changed onePullRequestPolicy, or null until the first write. See ProjectDto.OnePullRequestPolicyBy. */
  onePullRequestPolicyBy: string | null;
  /** When onePullRequestPolicy was last changed on this project, or null until the first write. See ProjectDto.OnePullRequestPolicyAt. */
  onePullRequestPolicyAt: string | null;
  /** How much the project matters to the loop. See ProjectDto.Priority. */
  priority: ProjectPriority;
  /** Who last changed priority, or null until the first write. See ProjectDto.PriorityBy. */
  priorityBy: string | null;
  /** When priority was last changed on this project, or null until the first write. See ProjectDto.PriorityAt. */
  priorityAt: string | null;
}

/** One standard capability a ladder level asks for. Mirrors LadderCapabilityDto. */
export interface LadderCapability {
  name?: string | null;
  statement: string;
  howToTell?: string | null;
}

/** What a project's ladder says of one level; every field may be absent. Mirrors LadderLevelDto. */
export interface LadderLevel {
  name?: string | null;
  meaning?: string | null;
  /** none, epic or ambition; absent means none. */
  files?: string | null;
  design?: boolean | null;
  preApproved?: boolean | null;
  brief?: string | null;
  capabilities?: LadderCapability[] | null;
}

/** A whole ladder as a proposal carries it: the stage names and levels 1 to 9 by number. Mirrors LadderDto. */
export interface LadderDocument {
  stages: Record<string, string>;
  levels: Record<string, LadderLevel>;
}

/** A project's ladder as GET and PUT /api/projects/{id}/ladder answer it. Mirrors ProjectLadderDto.
    `version` is 0 where none was ever written; `yaml` is empty then, and after a clear. */
export interface ProjectLadder {
  version: number;
  stages: Record<string, string>;
  levels: Record<string, LadderLevel>;
  yaml: string;
  updatedAt: string | null;
  updatedBy: string | null;
}

/** One proposal to change a project's ladder. Mirrors LadderProposalDto, less the fields the screen does not draw. */
export interface LadderProposal {
  id: number;
  projectId: number;
  reason: string;
  issueKey: string | null;
  issueTitle: string | null;
  author: string;
  state: string;
  createdAt: string;
  basedOnVersion: number;
  /** True while the proposal is pending and the ladder has moved on from the version it was based on. */
  outOfDate: boolean;
  /** The whole ladder the proposal would write. */
  proposed: LadderDocument;
  proposedYaml: string;
  /** The ladder it was proposed against; null where there was none. */
  before: LadderDocument | null;
}

/** One git remote bound to a project, as the server reads it back. */
export interface ProjectRepository {
  remote: string;
  /** What RemoteIdentity.Canonical folded `remote` to - display only, never recomputed here. */
  canonical: string;
  baseBranch: string | null;
  /** True when the repository takes a changelog file; an owner elects it. */
  changelog: boolean;
}

/** One person's role on a project, as the server reads it back. */
export interface ProjectMember {
  personId: string;
  name: string;
  role: string;
  /** On a list: the name of the key the member let in as their agent, or null. Boards never carry one. */
  agent?: string | null;
  /** The id of that key, on your own row alone; every other row says null. It is the id a hand-off names. */
  agentId?: string | null;
  /** On a project: the forge account the member opens pull requests from, as typed, or null. A list's members never carry one. */
  forgeLogin?: string | null;
  /** On a project: whether the member's outside pull requests are approved in advance. Needs a forge account. */
  preApprovesPullRequests?: boolean;
  /** Who last changed that switch, or null until the first change. */
  preApprovesPullRequestsBy?: string | null;
  /** When that switch last changed, or null until the first change. */
  preApprovesPullRequestsAt?: string | null;
  /** On a project: when the member is away until, an ISO time, or null when they are not away or the time has passed. */
  awayUntil?: string | null;
}

/** One entry in the ordered list a PUT replaces the whole set with - the first is the primary. */
export interface ProjectRepositoryWriteRequest {
  remote: string;
  baseBranch?: string | null;
  /** Leaving it out writes false: the list is replaced whole. */
  changelog?: boolean;
}

export interface Status {
  id: number;
  name: string;
  sortOrder: number;
  isTerminal: boolean;
  /** Parked work rather than a lane: no column, no drop target, and reachable
      only from the issue page's status bar. Every read sends every column,
      deferred ones included - `boardColumns` in lib/columns.ts is what drops
      them, and it is the one place that does. */
  isDeferred: boolean;
  /** The stored flag: whether the operator has ticked this column into the WIP
      section, whatever else is true of it. Not the same question as "does this
      column count towards the limit" - a deferred or terminal column keeps
      whatever it was flagged, and it is `WipSection.statusIds` that answers the
      counted question - see lib/wip.ts. */
  isWip: boolean;
  /** Whether an express issue standing here is carried on to the next column
      with no session - see Issue.express. Not a "whose column is this" flag:
      who works a column is still derived from the playbook matrix. */
  expressSkips: boolean;
  /** Whether a child standing here is carried on to the next column with no
      session while its parent stands in the implementation column. Nothing
      reads this yet. */
  parentPulls: boolean;
  /** Whether a program's own issues are born here rather than in the
      leftmost column - see HA-195. At most one column ever holds it. */
  agentFiles: boolean;
  /** Whether this is the column where code gets written. At most one column
      ever holds it. With none ticked, Hatch measures it as the column just
      left of review. A tick left on a deferred or done column is ignored. */
  isImplementation: boolean;
  /** Whether an owner or approver of the issue's project must move work into
      this column by hand - never a key, never a hop, never a dispatch (HA-293).
      Ticking mergesPullRequest requires this to be on first. */
  isProtected: boolean;
  /** Whether the runner merges an issue's pull request once it stands here,
      current and green, with no session (HA-289). Requires isProtected. */
  mergesPullRequest: boolean;
  /** The runner tags this column requires: only a runner advertising every one
      of them (and every tag the project and ticket add) is handed a session out
      of it. Empty means the column adds nothing. See StatusDto.RunnerTags. */
  runnerTags: string[];
  /** `#rrggbb`, lower case. What the column, the drag feedback and the issue
      page's status pill are all painted from - see lib/color.ts. */
  color: string;
}

/** The board's WIP section: one set of columns, and every slice Hatch knows -
    `story,bug` then `epic`, always both, in that order. Mirrors
    WipSectionDto. */
export interface WipSection {
  /** The flagged columns that actually count: `Status.isWip` is true and the
      column is neither deferred nor terminal, in board order. */
  statusIds: number[];
  /** Always two entries, `story,bug` then `epic`. */
  slices: WipSliceSetting[];
}

/** One slice of the section, as the settings route reads it: which types it
    counts, and what its limit is - null where no row is held for it. Mirrors
    WipSliceDto. */
export interface WipSliceSetting {
  types: IssueType[];
  limit: number | null;
  /** Set where the limit is held as a multiple of runners: how many per runner. `limit` is then what it comes to. */
  perRunner: number | null;
  /** The runners that count right now, when `perRunner` is set. */
  runners: number | null;
}

/** A write to the section: absent or undefined leaves a field alone, the bulk
    rule every other clearable field in Hatch follows. Mirrors
    WipSectionRequest. */
export interface WipSectionRequest {
  /** `''` clears the stories-and-bugs limit; a whole number of one or more sets it. */
  limit?: string;
  /** The whole section, not a delta - `[]` clears it. */
  statusIds?: number[];
  /** The same rule as `limit`, for the epic slice. */
  epicLimit?: string;
}

/** Which kind of thing an assignee is. Mirrors ActorKind. */
export type AssigneeKind = 'person' | 'key';

/** Who owns an issue - a person, or an API key. Mirrors AssigneeDto.

    Absent is written as `null` everywhere and never as an empty object, so the
    test is always `assignee && …`. An assignee whose person has been deleted or
    whose key has been revoked arrives as null too: the server resolves only a
    live identity, and does it at every reader at once. */
export interface Assignee {
  kind: AssigneeKind;
  id: string;
  name: string;
}

/** The picker's rows and the answer to "who am I", in one read - see
    AssigneeDirectoryDto. `me` is null where nobody is signed in, which is the
    ordinary state of local development, and the **Assign to me** press is
    simply absent there. */
export interface AssigneeDirectory {
  me: Assignee | null;
  assignees: Assignee[];
}

/** Who an issue is to belong to. Both fields null is the unassign; exactly one
    of them is refused by the server with a sentence. Mirrors AssigneeRequest -
    what you read minus the name, so there is one shape to learn. */
export interface AssigneeRequest {
  kind: AssigneeKind | null;
  id: string | null;
}

/** The record that an issue came from outside, as stored - see ContributionDto.
    Nullable fields are null where the pull request or the origin Hatch did not
    say; a mirrored ancestor has no pull request of its own. */
export interface ContributionRecord {
  pullRequestUrl: string | null;
  headBranch: string | null;
  authorLogin: string;
  authorAssociation: string;
  filedAt: string;
  filedBy: string;
  originInstance?: string | null;
  originProjectKey?: string | null;
  originKey?: string | null;
  envelopeVersion?: number | null;
  envelopeNote?: string | null;
}

/** How far an issue leans on a local model rather than the cloud one: `none` runs
    as it always has, `prefer` uses a local model where one can do the work,
    `require` runs on nothing else. */
export type LocalModel = 'none' | 'prefer' | 'require';

/** How far a session may change an issue's title - see TitleLevels. Never inherited. */
export type TitleLevel = 'rewrite' | 'tidy' | 'locked';

/** What a ticket is, whatever its type: a new feature, a bug fix, or neither
    said - see Categories in Dtos.cs. Its own, never inherited. */
export type Category = 'feature' | 'bug' | 'none';

/** Who works an issue: `human` is a person's own, `local` is somebody working
    it outside the runners, `agent` is the loop's, and `inherit` takes the
    nearest ancestor's own value, or `agent` with nothing set. Human and local
    both keep the runners off. See HumanWorkValues. */
export type HumanWork = 'human' | 'local' | 'agent' | 'inherit';

/** A card on the board. No description and no comments - see IssueCardDto. */
export interface IssueCard {
  key: string;
  projectKey: string;
  type: IssueType;
  title: string;
  statusId: number;
  rank: number;
  parentKey: string | null;
  /** When it becomes workable, or null if it always was. See `Moment` in lib/schedule.ts. */
  readyAt: string | null;
  /** When it is owed, or null. Same two forms as `readyAt`. */
  dueAt: string | null;
  /** Questions on this issue nobody has answered. Non-zero means it is waiting
      on a person, and the board says so - see IssueCardDto.OpenQuestions. */
  openQuestions: number;
  /** The ticket's own category - see IssueCardDto.Category. Absent reads as none. */
  category?: Category;
  /** When it entered the column it is in now, or absent. The server reads it off
      the issue's own events. */
  enteredColumnAt?: string;
  /** The server's verdict: it has sat in this column longer than is normal for
      it. Absent reads as not aged. */
  aged?: boolean;
  /** Seconds it was paused since it entered the column, which its age leaves
      out. The server works it out only for a card that may be aged. */
  pausedSeconds?: number;
  /** When anything last happened on the issue, ISO 8601, or absent. */
  activityAt?: string | null;
  /** Why the ticket is parked, or null where it is not. Absent from a server older than the field. */
  parked?: Parked | null;
  /** Whether open human work can be started, and what blocks it. Null on every
      other issue, and absent from a server older than the field. */
  humanWorkState?: HumanWorkState | null;
  /** Who owns this card, or null for nobody - which is most of the board, and
      why the card draws no element at all rather than an empty chip. */
  assignee: Assignee | null;
  /** The record that this card came from outside, or null. Optional as
      `filedFromKey` is, so a response without it still reads as no record. */
  contribution?: ContributionRecord | null;
  /** The trunks this issue is fixing; null where no trunk build names it. Absent from a server older than the field. */
  trunkFix?: TrunkFix[] | null;
  /** The lease a running dispatcher holds on this issue, or null. */
  claim: IssueClaim | null;
  /** *This one first.* The server serves an expedited card above every
      non-expedited one in its column, so nothing here sorts - see
      IssueCardDto.Expedited. Derived from the effective level - true at
      expedited and emergency, false at normal, economy and paused - and kept
      alongside it rather than replaced by it, so a reader that only cares
      whether this one goes first does not have to know there are six
      levels. */
  expedited: boolean;
  /** The level's name - `'paused'`, `'economy'`, `'low'`, `'normal'`,
      `'expedited'` or `'emergency'` - see IssueCardDto.Priority and
      PriorityLevels. The raw level, for the one place that needs to tell
      expedited apart from emergency rather than collapse them: the
      optimistic float in lib/place.ts. */
  priority: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused';
  /** The level this issue's own row carries, regardless of what it inherits.
      See IssueCardDto.PriorityOwn. */
  priorityOwn: PriorityOwn;
  /** The ancestor `priority` was inherited from, or null when the effective
      level is this issue's own, or Normal. See IssueCardDto.PriorityFrom. */
  priorityFrom: string | null;
  /** Carried past a column marked *Express skips* with no session, as long as
      it has no unanswered question. A gate-passer and not a sort key - the
      opposite of `expedited` - so nothing here sorts either. See
      IssueCardDto.Express. */
  express: boolean;
  /** The level's name - `'none'`, `'express'` or `'preapproved'` - see
      IssueCardDto.PreApproval and PreApprovalLevels. Walked live to the
      nearest ancestor that is not none. */
  preApproval: 'none' | 'express' | 'preapproved';
  /** The level this issue's own row carries, regardless of what it inherits.
      See IssueCardDto.PreApprovalOwn. */
  preApprovalOwn: PreApprovalOwn;
  /** The ancestor `preApproval` was inherited from, or null when the
      effective level is this issue's own, or none. See
      IssueCardDto.PreApprovalFrom. */
  preApprovalFrom: string | null;
  /** The ancestor whose pre-approval stopped at a project line, so it is not
      honoured here, or null where there is none or it is outside the reader's
      scope. See IssueCardDto.PreApprovalPassedOver. */
  preApprovalPassedOver?: string | null;
  /** The level that ancestor carries. Survives masking where the key does not,
      so a masked one still reads as not honoured. See
      IssueCardDto.PreApprovalPassedOverLevel. */
  preApprovalPassedOverLevel?: 'none' | 'express' | 'preapproved' | null;
  /** The priority counterpart of `preApprovalPassedOver`. See
      IssueCardDto.PriorityPassedOver. */
  priorityPassedOver?: string | null;
  /** The priority counterpart of `preApprovalPassedOverLevel`. See
      IssueCardDto.PriorityPassedOverLevel. */
  priorityPassedOverLevel?: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused' | null;
  /** The parent that is in progress but whose pull this issue does not take,
      across a project line, or null. See IssueCardDto.PullPassedOver. */
  pullPassedOver?: string | null;
  /** This issue has a parent in a project the reader's scope does not hold.
      `parentKey` is null and nothing else of the parent is told. Absent is
      false. See IssueCardDto.ParentBeyondScope. */
  parentBeyondScope?: boolean;
  /** Some child of this issue is in a project the reader's scope does not
      hold. No key and no count of it is told. Absent is false. See
      IssueCardDto.ChildBeyondScope. */
  childBeyondScope?: boolean;
  /** This issue has a child, in any project - what a `work` ticket is counted
      by in the WIP section. Absent is false. See IssueCardDto.HasChildren. */
  hasChildren?: boolean;
  /** The values whose from-key was blanked because the ancestor it names is
      outside the reader's scope - any of 'priority', 'preApproval',
      'localModel', 'humanWork', 'onePr', 'dangerous', 'preApprovalPassedOver',
      'priorityPassedOver' and 'pullPassedOver'. The value itself still applies. Absent is none.
      See IssueCardDto.FromBeyondScope. */
  fromBeyondScope?: string[];
  /** The local-model level in effect - `'none'`, `'prefer'` or `'require'` -
      walked live to the nearest ancestor that is not none. Recorded and shown
      only: the loop does not act on it yet. See IssueCardDto.LocalModel. */
  localModel: LocalModel;
  /** The level this issue's own row carries, regardless of what it inherits.
      See IssueCardDto.LocalModelOwn. */
  localModelOwn: LocalModel;
  /** The ancestor `localModel` was inherited from, or null when the effective
      level is this issue's own, or none. See IssueCardDto.LocalModelFrom. */
  localModelFrom: string | null;
  /** Who works this issue, live - `'human'`, `'local'` or `'agent'` - walked
      to the nearest ancestor whose own value is not inherit; `'agent'` with
      nothing set. See IssueCardDto.HumanWork. */
  humanWork: HumanWork;
  /** This issue's own override - `'human'`, `'local'`, `'agent'` or `'inherit'`. See
      IssueCardDto.HumanWorkOwn. */
  humanWorkOwn: HumanWork;
  /** The ancestor `humanWork` was inherited from, or null when the effective
      value is this issue's own, or nothing is set. See IssueCardDto.HumanWorkFrom. */
  humanWorkFrom: string | null;
  /** The runner tags effective for this issue, walked live to the nearest
      ancestor (or project) that carries any. See IssueCardDto.RunnerTags. */
  runnerTags: string[];
  /** The runner tags this issue's own row carries, regardless of what it
      inherits. See IssueCardDto.RunnerTagsOwn. */
  runnerTagsOwn: string[];
  /** Where each effective runner tag came from - the project or an ancestor
      issue. See IssueCardDto.RunnerTagsFrom. */
  runnerTagsFrom: RunnerTagSource[];
  /** The reason this issue's own row carries, or null where it is not
      flagged itself. See IssueCardDto.DangerousOwn. */
  dangerousOwn: string | null;
  /** The reason that applies: this issue's own, else the nearest flagged
      ancestor's, else null. See IssueCardDto.Dangerous. */
  dangerous: string | null;
  /** The key of the ancestor `dangerous` comes from; null when it is this
      issue's own or there is none. See IssueCardDto.DangerousFrom. */
  dangerousFrom: string | null;
  /** The runners this issue itself omits, one row each. See IssueCardDto.OmittedRunnersOwn. */
  omittedRunnersOwn: RunnerOmission[];
  /** The runners omitted for this issue: its own and every ancestor's. See
      IssueCardDto.OmittedRunners. */
  omittedRunners: RunnerOmission[];
  /** When an increment last left this ticket where it found it, or null.
      See IssueCardDto.StalledAt. */
  stalledAt: string | null;
  /** One sentence saying why, or null. See IssueCardDto.StalledWhy. */
  stalledWhy: string | null;
  /** A person has said the loop is to keep off this ticket until they say
      otherwise. See IssueCardDto.Held. */
  held: boolean;
  /** The pull request recorded on this issue, or null where none is. See
      IssueCardDto.PullRequestUrl. */
  pullRequestUrl: string | null;
  /** Whether this issue's story shares one branch and one pull request across
      its tasks - the nearest story's own override, else the project's default.
      Walked live at read; false where no story sits above. See
      IssueCardDto.OnePr. */
  onePr: boolean;
  /** This story's own override: true, false, or null to follow the project.
      Always null on anything but a story. See IssueCardDto.OnePrOwn. */
  onePrOwn: boolean | null;
  /** The story `onePr` was read from, or null when it is this issue's own, the
      project's, or does not exist. See IssueCardDto.OnePrFrom. */
  onePrFrom: string | null;
  /** When this issue last entered a terminal column, or null. See
      IssueCardDto.ClosedAt. */
  closedAt?: string | null;
  /** Why the issue finished with no code, or absent; null on an issue with
      children, whatever it declared. See IssueCardDto.NoCode. */
  noCode?: string | null;
  /** Whether a person marked this issue for a design session before it is
      broken down. Absent reads as false. See IssueCardDto.Design. */
  design?: boolean;
  /** When the mark was turned on, or null while it is off. Not when the
      design was done; see designDoneAt. See IssueCardDto.DesignedAt. */
  designedAt?: string | null;
  /** When the design was finished, or null while it waits. See
      IssueCardDto.DesignDoneAt. */
  designDoneAt?: string | null;
  /** When a person marked this ticket to be split, or null while it is not. Absent reads as not marked.
      See IssueCardDto.SplitAskedAt. */
  splitAskedAt?: string | null;
  /** The open question the mark names. See IssueCardDto.SplitAskedQuestionId. */
  splitAskedQuestionId?: number | null;
  /** The words of that question. See IssueCardDto.SplitAskedQuestion. */
  splitAskedQuestion?: string | null;
  /** Who filed this issue - a person's or an API key's name, never a person
      id. See IssueCardDto.CreatedBy. */
  createdBy: string;
  /** The level of the project this issue sits in: `paused`, `normal` or
      `expedited`. See IssueCardDto.ProjectPriority. */
  projectPriority: ProjectPriority;
}

/** The lease a running dispatcher holds on an issue - see IssueClaimDto.
    Null on the issue where nothing holds it, and null where the claim has
    expired: the server does that arithmetic, so nothing here has to.

    There is no token, and there is not meant to be one. The token is the
    capability a heartbeat and a release present, and a board read that carried
    it would let anybody holding a board read steal a lease. */
export interface IssueClaim {
  claimedBy: string;
  /** The runner holding it, as it names itself - a character from the cast
      list, or `HATCH_RUNNER`'s override. */
  runner: string;
  claimedAt: string;
  /** When the holder was last heard from. The lease is over when this is older than the TTL. */
  heartbeatAt: string;
  /** A line the holder is carrying: what it is doing right now, or null if it has not said. */
  chatter: string | null;
  chatterAt: string | null;
  /** The lease the heartbeat is judged against, in seconds - the server's own
      Hatch:ClaimTtlSeconds, on every read a claim rides.

      It is not what decides whether there is a claim: the server already did
      that, and an expired one arrives as null. It is what lets a client say
      how much of the lease has gone unspoken, so `last heard from 4 minutes
      ago` can be read as fine under an hour-long lease and as a runner going
      quiet under a five-minute one. */
  ttlSeconds: number;
  /** The quiet window this claim is judged against, in seconds - its own
      where its playbook set one, the board's otherwise, `0` when lapsing is
      off for it. Lets a client say when a claim goes quiet; it is not what
      decides that, and an already-quiet claim still arrives as null. */
  stallLapseSeconds: number;
}

/** One check that failed, and a link to it where the forge gave one. Mirrors FailingCheckDto. */
export interface FailingCheck {
  name: string;
  /** An absolute http(s) address, or null. The board stores anything else as null. */
  url: string | null;
}

/** What the build on one sha of the issue's branch came to in one repository.
    Mirrors BuildCheckDto. */
export interface BuildCheck {
  /** The remote as the runner spelled it. */
  remote: string;
  /** The remote's canonical form - the verdict's identity within its issue. */
  canonical: string;
  branch: string;
  /** The tip of the branch that the verdict is about. */
  sha: string;
  /** When the board first heard about `sha`. */
  shaSince: string;
  /** `passed`, `failed`, `pending` or `none`. */
  verdict: string;
  /** The checks that failed; empty unless the verdict is `failed`. */
  failing: FailingCheck[];
  /** Whether a build increment pushed `sha`. */
  pushedByIncrement: boolean;
  checkedAt: string;
  runner: string;
  checkedBy: string;
}

/** One trunk an issue is fixing, as an issue's read carries it. Mirrors TrunkFixDto. */
export interface TrunkFix {
  /** The repository, in its canonical form. */
  canonical: string;
  trunk: string;
  /** The trunk's tip the verdict is about. */
  sha: string;
  /** When the trunk began failing, or null where that was not kept. */
  since: string | null;
  /** Every check name that has failed since then. */
  checks: string[];
}

/** One stored trunk verdict: the build on the tip of one repository's trunk. Mirrors TrunkBuildDto. */
export interface TrunkBuild {
  id: number;
  /** The remote as the runner spelled it. */
  remote: string;
  /** The remote's canonical form - the verdict's identity across every project, not only one issue's. */
  canonical: string;
  /** The trunk's name, as the runner's own workspace reported it. */
  trunk: string;
  /** The trunk's tip that the verdict is about. */
  sha: string;
  /** When the board first heard about `sha`. */
  shaSince: string;
  /** `passed`, `failed`, `pending` or `none`. */
  verdict: string;
  /** The checks that failed; empty unless the verdict is `failed` or a `pending` one already carries some. */
  failing: FailingCheck[];
  checkedAt: string;
  runner: string;
  checkedBy: string;
  /** The same key as `fixIssueKey`, for a runner built before it was renamed. */
  bugIssueKey: string | null;
  /** The project that binds this repository, or null when none does - what the File a bug? dialog reads its approve permission from. */
  projectKey: string | null;
  /** The issue fixing this trunk, or null when none is named - the bug filed from it, see HA-95. Absent from a server older than the field. */
  fixIssueKey?: string | null;
  /** Every check name that has failed since the trunk began failing; null while it is not in an outage. Absent from a server older than the field. */
  outageChecks?: string[] | null;
}

/** The fields HA-406's modal can set before filing - see
    TrunkBuildBugRequest. All optional; omitting one files as the route files
    without a body. `preApproval` is `none`, `express` or `preapproved`;
    `express` is the older spelling, honoured only where it is absent. */
export interface TrunkBuildBugRequest {
  express?: boolean | null;
  preApproval?: string | null;
  priority?: string | null;
  statusId?: number | null;
}

/** Mirrors GooseFindingBugRequest: the trunk build's fields, plus the project
    to file under. `projectKey` is sent only for a finding that names no
    project of its own - the route refuses one that differs from the finding's. */
export interface GooseFindingBugRequest extends TrunkBuildBugRequest {
  projectKey?: string | null;
}

/** Mirrors PlaybookFileRequest. */
export interface PlaybookFileRequest {
  remote: string;
  trunk: string;
  sha: string;
  /** The blob's bytes, base64-encoded; null means the trunk has no file at this path. */
  content: string | null;
  /** The forge link the runner reported for the path on this trunk, or null where it has none. */
  url: string | null;
  runner: string;
}

/** One playbook row as the server resolved it when it parsed the file - status
    ids only, normalized/defaulted the same way CreatePlaybook resolves a row
    before storing a playbook. Mirrors PlaybookFileRow. */
export interface PlaybookFileRow {
  fromStatusId: number;
  toStatusId: number;
  types: IssueType[];
  shape: PlaybookShape;
  prompt: string;
  model: string;
  effort: string;
  budget: number | null;
  briefLimit: number | null;
  deniedTools: string[];
  isCheck: boolean;
  quietLimitSeconds: number | null;
  maxRunSeconds: number | null;
  /** The Ollama id a move under this row runs on when it runs locally, or null for never. */
  localModel: string | null;
}

/** PlaybookFileRow with its status ids resolved to the board's current names
    - the shape a client reads. Mirrors PlaybookFileRowDto. */
export interface PlaybookFileRowDto {
  fromStatusId: number;
  fromStatusName: string;
  toStatusId: number;
  toStatusName: string;
  types: IssueType[];
  shape: PlaybookShape;
  prompt: string;
  model: string;
  effort: string;
  budget: number | null;
  briefLimit: number | null;
  deniedTools: string[];
  isCheck: boolean;
  quietLimitSeconds: number | null;
  /** The server's sentence for a row the dispatcher can never pick; null when reachable. */
  unreachableReason: string | null;
  maxRunSeconds: number | null;
  /** The Ollama id a move under this row runs on when it runs locally, or null for never. */
  localModel: string | null;
}

/** Mirrors PlaybookFileDto. */
export interface PlaybookFileDto {
  id: number;
  remote: string;
  canonical: string;
  trunk: string;
  sha: string;
  state: string;
  hash: string | null;
  rows: PlaybookFileRowDto[];
  problem: string | null;
  lastGoodSha: string | null;
  lastGoodHash: string | null;
  url: string | null;
  checkedAt: string;
  runner: string;
  checkedBy: string;
}

/** Mirrors PlaybookFilesDto. */
export interface PlaybookFilesDto {
  path: string;
  files: PlaybookFileDto[];
}

/** One dependency a repository's declaration names. Mirrors DependencyFileEntryDto. */
export interface DependencyFileEntry {
  id: string;
  label: string;
  version: string | null;
}

/** Mirrors DependencyFileDto. */
export interface DependencyFileDto {
  id: number;
  remote: string;
  canonical: string;
  trunk: string;
  sha: string;
  state: string;
  hash: string | null;
  entries: DependencyFileEntry[];
  problem: string | null;
  lastGoodSha: string | null;
  lastGoodHash: string | null;
  url: string | null;
  checkedAt: string;
  runner: string;
  checkedBy: string;
}

/** Mirrors DependencyFilesDto. */
export interface DependencyFilesDto {
  path: string;
  files: DependencyFileDto[];
}

/** Mirrors ChangelogFileDto. state is current, behind, absent or foreign. */
export interface ChangelogFileDto {
  id: number;
  remote: string;
  canonical: string;
  trunk: string;
  sha: string;
  state: string;
  hash: string | null;
  behind: number | null;
  problem: string | null;
  url: string | null;
  checkedAt: string;
  runner: string;
  checkedBy: string;
}

/** Mirrors ChangelogFilesDto. */
export interface ChangelogFilesDto {
  path: string;
  elected: string[];
  files: ChangelogFileDto[];
  electedRemotes: string[] | null;
}

/** One runner's verdict on one repository. Mirrors MergeCheckDto. */
export interface MergeCheck {
  /** The remote as the runner spelled it. */
  remote: string;
  /** The remote's canonical form - the verdict's identity within its issue. */
  canonical: string;
  /** The trunk the branch was merged against, and where it stood. */
  trunk: string;
  trunkSha: string;
  /** `clean`, `conflicted`, `none` (no unmerged branch on origin is named for
      the issue) or `ambiguous` (more than one is). */
  verdict: string;
  /** The issue's branch and where it stood; null for `none` and `ambiguous`. */
  branch: string | null;
  branchSha: string | null;
  /** The conflicted paths, sorted. Empty unless the verdict is `conflicted`. */
  files: string[];
  /** Whether the branch already held the trunk's tip. `false` for a clean
      merge that is not yet an ancestor, or for `conflicted`. Null for
      `none`/`ambiguous`, and on a verdict stored before this field existed. */
  holdsTrunk: boolean | null;
  checkedAt: string;
  runner: string;
  checkedBy: string;
  /** The path of the project's playbook file this branch's pull request
      changes, as the runner found it in the branch's diff. Null when it does
      not, or for `none`/`ambiguous`, which name no branch. */
  playbookFilePath: string | null;
  /** The path of the project's dependency file (.hatch/dependencies.json)
      this branch's pull request changes, as the runner found it in the
      branch's diff. Null when it does not, or for `none`/`ambiguous`, which
      name no branch. */
  dependencyFilePath: string | null;
}

/** The kind of work an issue in the merges column is, and why it is not work
    where it is not. Mirrors MergeWorkDto. */
export interface MergeWork {
  kind: string;
  sentence: string;
}

/** One recorded landing: where an issue's work reached a repository's trunk. Mirrors LandingDto. */
export interface Landing {
  remote: string;
  canonical: string;
  trunk: string;
  sha: string;
  containedBy: string | null;
  recordedAt: string;
  checkedAt: string | null;
}

/** A pull request that is written and waiting to be opened. See WaitingPullRequestDto. */
export interface WaitingPullRequest {
  title: string;
  body: string;
  branch: string;
  sha: string;
  /** The remote of the repository the branch is in, or null where it was not said. */
  remote: string | null;
  /** The name that wrote it - a person's or a key's. */
  runner: string;
  /** Why it could not be opened where it was written. */
  why: string;
  at: string;
}

/** Who asked for a todo. Mirrors AskedByDto. */
export interface AskedBy {
  name: string;
  /** Null where no person was picked, or the one picked has since been deleted. */
  personId: string | null;
}

/** Where a todo's ask came from. Mirrors SourceDto. */
export interface TodoSource {
  kind: 'meeting' | 'slack' | 'email' | 'other';
  /** Plain text, as typed. */
  quote: string | null;
  /** An http(s) URL, or null. */
  link: string | null;
  /** The meeting, channel or thread it came from, as typed, or null. */
  name: string | null;
}

/** How a todo is tied to an issue. See TodoLinkNames in Hatch.Contracts. */
export type TodoLink = 'pulled-in' | 'filed' | 'waits';

/** A todo tied to the issue being read, and how. See LinkedTodoDto. */
export interface LinkedTodo {
  key: string;
  title: string;
  state: 'open' | 'done' | 'dropped';
  listKey: string;
  listName: string;
  links: TodoLink[];
}

export interface Issue {
  key: string;
  /** Why the ticket is parked, or null where it is not. See IssueCard.parked. */
  parked?: Parked | null;
  /** Why the board calls this open ticket under an epic stuck, one sentence, or null. The single issue read alone carries it. */
  stuck?: string | null;
  /** See IssueCard.humanWorkState. */
  humanWorkState?: HumanWorkState | null;
  /** A todo's alone, and absent or null where it does not say. */
  askedBy?: AskedBy | null;
  /** The same, for where the ask came from. */
  source?: TodoSource | null;
  /** A todo's alone: whether it is marked as needing a ticket. Null on a board issue, and absent from a server older than the field. */
  needsTicket?: boolean | null;
  /** A todo's alone: whether it is left out of the client's report. Null on a board issue, and absent from a server older than the field. */
  leftOutOfReport?: boolean | null;
  projectId: number;
  projectKey: string;
  type: IssueType;
  title: string;
  description: string;
  /** What Hatch has to say about the issue, beside the person's description. Empty where there is none. */
  specification: string;
  statusId: number;
  rank: number;
  parentKey: string | null;
  childKeys: string[];
  /** What must be done before this is implemented, in key order. An edge is
      satisfied only once the issue it names is in a terminal column, so a
      blocker sitting in review still blocks. */
  dependsOnKeys: string[];
  /** The issues waiting on this one - the same edges read backwards. Not
      editable from this issue's page: an edge is owned by the issue that
      waits. */
  dependentKeys: string[];
  readyAt: string | null;
  dueAt: string | null;
  /** Where the work is being reviewed, or null while it is nowhere. An absolute
      http(s) URL - see EfHatchIssue.PullRequestUrl for why it is one and not a
      list of them. */
  pullRequestUrl: string | null;
  /** The model every agent increment dispatched for this issue runs on, or null
      for whatever the playbook for its next move names. One of PLAYBOOK_MODELS,
      or a pinned id somebody set through the API. */
  modelOverride: string | null;
  /** The thinking budget those increments run at, or null for the playbook's.
      Independent of `modelOverride`: an issue may carry either, both or
      neither. One of PLAYBOOK_EFFORTS. */
  effortOverride: string | null;
  /** A model tier pick (haiku, sonnet or opus) for planning moves, or null.
      A move on that side of the board runs on it where it is lower than the
      playbook row's model. */
  planningModel: string | null;
  /** The effort of the planning pick, or null. One of PLAYBOOK_EFFORTS. */
  planningEffort: string | null;
  /** Who last changed the planning pick, or null. */
  planningPickBy: string | null;
  /** The same as `planningModel`, for coding moves. */
  codingModel: string | null;
  /** The effort of the coding pick, or null. */
  codingEffort: string | null;
  /** Who last changed the coding pick, or null. */
  codingPickBy: string | null;
  /** What to do, how long it takes and what it is done with, or null where nobody wrote a note. Information and not
      permission - see IssueDto.HumanNote. */
  humanNote?: HumanNote | null;
  /** The area and level a climb filed this issue for, or null for any other issue. Only the single read and the writes
      that answer with it carry it. */
  climbLevel?: { areaId: number; areaName: string; level: number; levelName: string } | null;
  /** Who owns it, or null for nobody. Readable by anybody a dispatch reaches
      and writable only by a person, through its own route - see
      AssigneeController. */
  assignee: Assignee | null;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  /** The lease a running dispatcher holds on this issue, or null - the same
      shape the card carries, and null once it has expired. */
  claim: IssueClaim | null;
  /** *This one first.* The board floats it to the top of its column and the
      dispatcher considers it before anything else - and nothing else changes,
      because it is a sort key and not a gate. Readable by anybody a dispatch
      reaches and writable only by a person, through its own route - see
      IssueExpediteController. Derived from `priority` - see IssueCard.expedited. */
  expedited: boolean;
  /** The level's name - see IssueCard.priority and IssueDto.Priority. */
  priority: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused';
  /** The level this issue's own row carries, regardless of what it inherits.
      See IssueCard.priorityOwn and IssueDto.PriorityOwn. */
  priorityOwn: PriorityOwn;
  /** The ancestor `priority` was inherited from, or null when the effective
      level is this issue's own, or Normal. See IssueCard.priorityFrom and
      IssueDto.PriorityFrom. */
  priorityFrom: string | null;
  /** Carried past a column marked *Express skips* with no session, as long as
      it has no unanswered question - the opposite shape from `expedited`: a
      gate-passer, not a sort key. Derived from the effective pre-approval
      level - the one `preApproval` names - as
      `effective >= PreApprovalLevels.Express`. Readable by anybody a dispatch
      reaches and writable only by a person, through the pre-approval route. */
  express: boolean;
  /** The level's name - see IssueCard.preApproval and IssueDto.PreApproval. */
  preApproval: 'none' | 'express' | 'preapproved';
  /** The level this issue's own row carries, regardless of what it inherits.
      See IssueCard.preApprovalOwn and IssueDto.PreApprovalOwn. */
  preApprovalOwn: PreApprovalOwn;
  /** The ancestor `preApproval` was inherited from, or null when the
      effective level is this issue's own, or none. See
      IssueCard.preApprovalFrom and IssueDto.PreApprovalFrom. */
  preApprovalFrom: string | null;
  /** See IssueCard.preApprovalPassedOver and IssueDto.PreApprovalPassedOver. */
  preApprovalPassedOver?: string | null;
  /** See IssueCard.preApprovalPassedOverLevel and IssueDto.PreApprovalPassedOverLevel. */
  preApprovalPassedOverLevel?: 'none' | 'express' | 'preapproved' | null;
  /** See IssueCard.priorityPassedOver and IssueDto.PriorityPassedOver. */
  priorityPassedOver?: string | null;
  /** See IssueCard.priorityPassedOverLevel and IssueDto.PriorityPassedOverLevel. */
  priorityPassedOverLevel?: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused' | null;
  /** See IssueCard.pullPassedOver and IssueDto.PullPassedOver. */
  pullPassedOver?: string | null;
  /** See IssueCard.parentBeyondScope and IssueDto.ParentBeyondScope. */
  parentBeyondScope?: boolean;
  /** See IssueCard.childBeyondScope and IssueDto.ChildBeyondScope. */
  childBeyondScope?: boolean;
  /** See IssueDto.DependsOnBeyondScope. */
  dependsOnBeyondScope?: boolean;
  /** See IssueCard.fromBeyondScope and IssueDto.FromBeyondScope. */
  fromBeyondScope?: string[];
  /** The local-model level in effect - see IssueCard.localModel and
      IssueDto.LocalModel. */
  localModel: LocalModel;
  /** The level this issue's own row carries, regardless of what it inherits.
      See IssueCard.localModelOwn and IssueDto.LocalModelOwn. */
  localModelOwn: LocalModel;
  /** The ancestor `localModel` was inherited from, or null when the effective
      level is this issue's own, or none. See IssueCard.localModelFrom and
      IssueDto.LocalModelFrom. */
  localModelFrom: string | null;
  /** How far a session may change this issue's title - see IssueDto.TitleLevel.
      Its own, never inherited. Absent from a board that sends none, which reads
      as tidy. */
  titleLevel?: TitleLevel;
  /** The ticket's own category - see IssueDto.Category. Absent from a board
      that sends none, which reads as none. */
  category?: Category;
  /** True while the title is one the board composed itself and nobody has
      retitled since, so a session may still replace it - see
      IssueDto.TitleStandIn. */
  titleStandIn?: boolean;
  /** Why the upgrade that split old tickets left this one whole, or null or
      absent where it did not - see IssueDto.LeftWholeReason. */
  leftWholeReason?: string | null;
  /** The name in its history the reason names, where it names one. */
  leftWholeName?: string | null;
  /** Who works this issue, live - see IssueCard.humanWork and IssueDto.HumanWork. */
  humanWork: HumanWork;
  /** This issue's own override - see IssueCard.humanWorkOwn and IssueDto.HumanWorkOwn. */
  humanWorkOwn: HumanWork;
  /** The ancestor `humanWork` was inherited from, or null when the effective
      value is this issue's own, or nothing is set. See IssueCard.humanWorkFrom
      and IssueDto.HumanWorkFrom. */
  humanWorkFrom: string | null;
  /** The runner tags effective for this issue, walked live to the nearest
      ancestor (or project) that carries any. See IssueCard.runnerTags and
      IssueDto.RunnerTags. */
  runnerTags: string[];
  /** The runner tags this issue's own row carries, regardless of what it
      inherits. See IssueCard.runnerTagsOwn and IssueDto.RunnerTagsOwn. */
  runnerTagsOwn: string[];
  /** Where each effective runner tag came from - the project or an ancestor
      issue. See IssueCard.runnerTagsFrom and IssueDto.RunnerTagsFrom. */
  runnerTagsFrom: RunnerTagSource[];
  /** See IssueCard.dangerousOwn and IssueDto.DangerousOwn. */
  dangerousOwn: string | null;
  /** See IssueCard.dangerous and IssueDto.Dangerous. */
  dangerous: string | null;
  /** See IssueCard.dangerousFrom and IssueDto.DangerousFrom. */
  dangerousFrom: string | null;
  /** See IssueCard.omittedRunnersOwn and IssueDto.OmittedRunnersOwn. */
  omittedRunnersOwn: RunnerOmission[];
  /** See IssueCard.omittedRunners and IssueDto.OmittedRunners. */
  omittedRunners: RunnerOmission[];
  /** Why the issue finished with no code, or absent. See IssueDto.NoCode. */
  noCode?: string | null;
  /** When noCode was declared. See IssueDto.NoCodeAt. */
  noCodeAt?: string | null;
  /** See IssueCard.design. See IssueDto.Design. */
  design?: boolean;
  /** See IssueCard.designedAt. See IssueDto.DesignedAt. */
  designedAt?: string | null;
  /** See IssueCard.designDoneAt. See IssueDto.DesignDoneAt. */
  designDoneAt?: string | null;
  /** See IssueCard.splitAskedAt. See IssueDto.SplitAskedAt. */
  splitAskedAt?: string | null;
  /** See IssueCard.splitAskedQuestionId. See IssueDto.SplitAskedQuestionId. */
  splitAskedQuestionId?: number | null;
  /** See IssueCard.splitAskedQuestion. See IssueDto.SplitAskedQuestion. */
  splitAskedQuestion?: string | null;
  /** What a marked ticket is waiting to be split at, as one sentence. See IssueDto.SplitWaiting. */
  splitWaiting?: string | null;
  /** Who marked it. Only the single issue read carries it. See IssueDto.SplitAskedBy. */
  splitAskedBy?: string | null;
  /** Why no runner will take the mark, or absent. Only the single issue read carries it. See IssueDto.SplitHeld. */
  splitHeld?: string | null;
  /** A pull request written and waiting to be opened, or absent. See IssueDto.WaitingPullRequest. */
  waitingPullRequest?: WaitingPullRequest | null;
  /** See IssueCard.onePr and IssueDto.OnePr. */
  onePr: boolean;
  /** See IssueCard.onePrOwn and IssueDto.OnePrOwn. */
  onePrOwn: boolean | null;
  /** See IssueCard.onePrFrom and IssueDto.OnePrFrom. */
  onePrFrom: string | null;
  /** See IssueDto.OnePrEnforced. */
  onePrEnforced: boolean;
  /** The issue whose session filed this one, or null. Provenance only. See IssueDto.FiledFromKey. */
  filedFromKey?: string | null;
  /** The pitch a yes filed this issue from, or null. Only the single issue read carries it. */
  pitchId?: number | null;
  /** The record that this issue came from outside, or null. See IssueDto.Contribution. */
  contribution?: ContributionRecord | null;
  /** The trunks this issue is fixing; null where no trunk build names it. Absent from a server older than the field. */
  trunkFix?: TrunkFix[] | null;
  /** Every failing trunk of this issue's project, whether or not the issue fixes it; null where none fails. Only the single issue read carries it. */
  failingTrunks?: TrunkFix[] | null;
  /** Only the trunk-build bug route sets it: `filed` for a bug it filed, `elected` for an issue in flight that carries the fix. */
  trunkFixWhy?: 'filed' | 'elected' | null;
  /** The issues filed from this one, in key order. See IssueDto.FiledKeys. */
  filedKeys?: string[];
  /** Each split this ticket was part of, oldest first. Only the single issue read fills it. See IssueDto.SplitLineage. */
  splitLineage?: SplitLineage[];
  /** The todos tied to this issue in the lists the caller is in. Only the single issue read carries them. See IssueDto.Todos. */
  todos?: LinkedTodo[];
  /** See IssueDto.ReleaseNote. */
  releaseNote: string | null;
  /** When an increment last left this ticket where it found it, or null.
      See IssueCard.stalledAt and IssueDto.StalledAt. */
  stalledAt: string | null;
  /** One sentence saying why, or null. See IssueCard.stalledWhy and IssueDto.StalledWhy. */
  stalledWhy: string | null;
  /** A person has said the loop is to keep off this ticket until they say
      otherwise. See IssueCard.held and IssueDto.Held. */
  held: boolean;
  /** How long after `stalledAt` this issue resumes on its own, in seconds, or
      0 when the install has turned unattended resuming off. See
      IssueDto.StallResumeSeconds. */
  stallResumeSeconds: number;
  /** What a runner last found when it merged this issue's branch against the
      trunk, one verdict per repository. Empty until somebody has checked. Read
      through `conflictedChecks` - only a conflicted one is drawn. */
  mergeChecks: MergeCheck[];
  /** What the build on the tip of this issue's branch came to, one verdict per
      repository. Empty until a runner has read one. Read through
      `failedBuilds` - only a failed one is drawn. Absent from a board that
      predates them. */
  buildChecks?: BuildCheck[];
  /** One landing per repository whose trunk this issue's work has reached.
      Absent from a board that predates them, the same as buildChecks. */
  landings?: Landing[];
  /** The judge's answer for a row in the merges column, or null for a row
      anywhere else. See MergeHoldChip and IssueDto.MergeWork. */
  mergeWork?: MergeWork | null;
  /** What the forge last said of the pull request's standing against the
      trunk and the repository's rules - one of MergeStates - or null where none
      has been read. See PullRequestStateChips and
      IssueDto.PullRequestMergeState. Absent from a board that predates it. */
  pullRequestMergeState?: string | null;
  /** What the forge last said the pull request's reviews add up to - one of
      ReviewDecisions - or null where none has been read. See
      IssueDto.PullRequestReviewDecision. Absent from a board that predates it. */
  pullRequestReviewDecision?: string | null;
  /** The head sha the forge's answer was about, or null. See
      IssueDto.PullRequestHeadSha. */
  pullRequestHeadSha?: string | null;
  /** When the forge's answer was read, or null. See
      IssueDto.PullRequestReadAt. */
  pullRequestReadAt?: string | null;
  /** When this issue last entered a terminal column, or null. See
      IssueCard.closedAt and IssueDto.ClosedAt. */
  closedAt?: string | null;
  /** How many of an epic's stories may be in progress at once, or null for
      no limit - meaningful on an epic and on nothing else.
      Readable by anybody a dispatch reaches and writable only by a person,
      through its own route - see IssueWipLimitController. */
  wipLimit: number | null;
  /** Who last wrote each text, by name; null where unknown or empty. */
  descriptionWrittenBy: string | null;
  specificationWrittenBy: string | null;
  /** Whether that writer was a person or an API key. Null wherever the name is. */
  descriptionWrittenByKind: IssueWriterKind | null;
  specificationWrittenByKind: IssueWriterKind | null;
}

export type IssueWriterKind = 'person' | 'key';

/** An ordinary note, a question that needs deciding, the answer to one, or a
    message to whichever session is working the issue. Mirrors
    EfHatchComment.Kind; the empty string is a note. */
export type CommentKind = '' | 'question' | 'answer' | 'message' | 'repeat' | 'draft';

/** One answer a question offers up front. Mirrors QuestionOptionDto. */
export interface QuestionOption {
  /** The choice as it will be said, and what an answer's body becomes when it is taken. */
  label: string;
  /** What taking it means and what it costs. Absent on a choice that explains itself. */
  detail: string | null;
  /** The one the asker would take. At most one per question. */
  recommended: boolean;
  /** Taking it needs a person to do something. Absent on a question asked before this was said. */
  needsPerson?: boolean;
  /** It goes on without a person. At most one per question, never the recommended one. */
  goesOn?: boolean;
  /** The id of an image attachment that shows this option. Absent or null where it has none. */
  picture?: string | null;
}

export interface Comment {
  id: number;
  author: string;
  body: string;
  kind: CommentKind;
  /** The question this answers, on the same issue. Null on everything else. */
  answersId: number | null;
  /** The answers a question offers, or null on one asked in prose. */
  options: QuestionOption[] | null;
  createdAt: string;
  /** When a message was put in front of a session, or null while it has not
      been - and always null on any other kind. */
  deliveredAt: string | null;
  /** The runner that was holding the issue then, or whoever called where
      nothing was. Null while undelivered. */
  deliveredTo: string | null;
  /** How far work may go before this question is answered. Null on anything
      that is not a question. */
  level: QuestionLevel | null;
  /** On an answer inside a Question: whether it was given after its issue
      closed. False on every other comment. */
  answeredAfter: boolean;
  /** Which kind of caller wrote this. Mirrors ActorKind. Null on a comment
      the board wrote in its own voice, and on one written before the column
      existed. */
  authorKind: AssigneeKind | null;
  /** On a question set aside and asked again elsewhere: where it is asked now.
      Null on everything else. Mirrors AskedAgainDto. */
  askedAgain?: AskedAgain | null;
}

/** Where a question that was set aside is asked now. `key` is null where the
    reader may not see that ticket. */
export interface AskedAgain {
  key: string | null;
}

/** How far work may go on an issue before one of its questions is answered:
    `hold` nothing moves, `build` it is built and stands in review, `merge` it
    merges. Strictest first. */
export type QuestionLevel = "hold" | "build" | "merge";

/** A question with whatever has been said back to it. It is open where
    `answers` is empty and it was not asked again elsewhere. See QuestionDto. */
/** Why a question is a person's. Mirrors QuestionReasons. */
export type QuestionReason = 'user-sees' | 'money' | 'privacy-law' | 'hard-to-undo' | 'person-only';

/** How many questions were asked for one reason; `reason` is null for the ones
    that gave none. Mirrors DecisionReasonDto. */
export interface DecisionReasonCount {
  reason: QuestionReason | null;
  count: number;
}

export interface Question {
  id: number;
  issueKey: string;
  issueTitle: string;
  body: string;
  askedBy: string;
  askedAt: string;
  options: QuestionOption[] | null;
  answers: Comment[];
  /** How far work may go before this is answered. `hold` unless a person said
      otherwise; never null. */
  level: QuestionLevel;
  /** An open `merge` question on an issue that has shipped: the work went ahead
      on its recommendation and the answer is a look back. */
  lookBack: boolean;
  /** The key of the ambition above this question's issue, at any depth, or
      null where none stands above it. */
  ambitionKey?: string | null;
  /** How hard the recommendation is to undo: `easy`, `hard`, or null where the
      asker said nothing. */
  undo?: 'easy' | 'hard' | null;
  /** Why this is a person's question, or null where the asker gave none. */
  reason?: QuestionReason | null;
  /** When the board settled this question after it waited too long, or null
      where it never did. A settled question with no answer is a look back. */
  settledAt?: string | null;
  /** The option the board went ahead on, only while its settle stands: the
      recommended one, or where that needed a person, the one that does not. */
  settledOn?: string | null;
  /** When a person overturned this question, or null where nobody has. */
  overturnedAt?: string | null;
  /** When an open question will settle, and on what, or why it never will; on a
      settled one, the wait it settled on. Absent on an answered question. */
  settle?: QuestionSettle | null;
  /** How long the question's issue was paused since it was asked, which a wait
      leaves out. Sent by the Ballot alone; absent elsewhere. */
  parkedSeconds?: number;
  /** Set only on a question that was set aside: where it is asked now. */
  askedAgain?: AskedAgain | null;
}

/** The forecast of a question's clock. Mirrors QuestionSettleDto. */
export interface QuestionSettle {
  /** When the sweep will settle it, or null where it never will. */
  at: string | null;
  /** The option it will settle on, or null where it never will. */
  option: string | null;
  /** The recommended option needs a person to do something. */
  needsPerson: boolean;
  /** Why it never settles: `stopped`, `level-set`, `no-wait`,
      `no-recommendation`, `needs-person`, `dangerous`, `no-grade`, `parked`
      (the clock is stopped while the ticket is parked) or `split` (stopped
      while the ticket is waiting to be split). */
  why: string | null;
  /** The sentence for `why`. */
  whyText: string | null;
  /** When a person stopped the clock, or null where nobody has. */
  stoppedAt: string | null;
  /** On a settled question, the wait in minutes it settled on; null where it
      settled before that was recorded. */
  waitMinutes: number | null;
}

/** What overturning a look-back question answers with: the question, now
    answered, and the key of the task filed to bring the work in line - null for
    the board's own human-work question, where nothing was built and no task is
    filed. Mirrors QuestionOverturnDto. */
export interface QuestionOverturn {
  question: Question;
  taskKey: string | null;
}

/** What promoting an answer into a principle answers with: the ambition it
    landed on and the sentence it became. Mirrors QuestionPromoteDto. */
export interface QuestionPromote {
  ambitionKey: string;
  principle: string;
}

/** One issue on the ballot: a container for the issues below it that have a
    question waiting, and the holder of any waiting on itself. `excerpt` is the
    description's first lines, markdown as written - drawn as plain text. */
export interface BallotNode {
  key: string;
  projectKey: string;
  type: IssueType;
  title: string;
  excerpt: string;
  isTerminal: boolean;
  children: BallotNode[];
  questions: Question[];
  /** This issue's pictures. Empty where it links none. */
  pictures: Picture[];
}

/** One picture a ticket links: `/api/images/{id}` serves it. */
export interface Picture {
  id: string;
  /** The link's alt text, or `Picture N` where that is empty. */
  name: string;
}

/** Every question waiting on a person, under the topmost issue of each chain. */
export interface Ballot {
  roots: BallotNode[];
  /** The same questions as one list, in the order to answer them. */
  questions: BallotQuestion[];
}

/** One epic open beneath an ambition, as the Ambitions read draws it. */
export interface AmbitionOpenEpic {
  key: string;
  projectKey: string;
  title: string;
  statusId: number;
  statusName: string;
  /** The positions of the ambition's capabilities this epic serves, ascending. */
  serves: number[];
  waitsOnPerson: boolean;
  /** One line saying so, where `waitsOnPerson` is true. */
  why: string | null;
}

/** What stage an ambition is at, worked out by the server on each read. */
export type AmbitionStage =
  | 'budget spent'
  | 'running'
  | 'stopped'
  | 'complete'
  | 'ready'
  | 'shaping'
  | 'draft'
  | 'done'
  | 'shelved';

/** One ambition and where it stands: its stage and what it needs next, its
    capabilities counted four ways, the epics open beneath it, what it is for,
    what waits on the reader and what it has cost. The four counts add up to
    `capabilities`. */
export interface AmbitionRow {
  key: string;
  projectKey: string;
  title: string;
  statusId: number;
  statusName: string;
  stage: AmbitionStage;
  /** One sentence saying what the ambition needs or waits for. */
  stageWhy: string;
  /** How many epics run at once, read as one where the ambition sets none. */
  limit: number;
  capabilities: number;
  holds: number;
  inFlight: number;
  waitsOnPerson: number;
  notStarted: number;
  /** Of `holds`, those whose unbroken run of holds began within seven days. */
  newlyHolding: number;
  open: AmbitionOpenEpic[];
  /** The first sentence of the description as plain text, at most 200 characters; empty with no description. */
  summary: string;
  /** Open hold-level questions on the ambition and beneath it that the reader may see. */
  decisions: number;
  /** The budget and what has been spent, as the ambition's own page tells it. */
  budget: IssueBudget;
  /** Some child is in a project the reader's scope does not hold. */
  childBeyondScope: boolean;
  /** The column that shapes a draft into capabilities, or null where the
      ambition's project has no row flagged to shape ambitions. */
  shapingStatusId: number | null;
  /** That column's name, or null with `shapingStatusId`. */
  shapingStatusName: string | null;
  /** The implementation column a ready ambition starts in, or null on a board with none. */
  startStatusId: number | null;
  /** That column's name, or null with `startStatusId`. */
  startStatusName: string | null;
}

/** How far a capability's work has got, the first that is true: `delivered`
    (its newest verdict holds), `not_started` (no open epic serves it),
    `in_review` (an open epic serving it is in the review column or right of
    it), `building` (one is in the implementation column or right of it),
    else `planned`. */
export type CapabilityStage = 'delivered' | 'not_started' | 'planned' | 'building' | 'in_review';

/** The colour of a capability's dot: `delivered` (its newest verdict holds), `waiting` (open epics serve it and
    every one waits on a person), `in-progress` (open epics serve it and not every one waits), else `not-started`. */
export type CapabilityState = 'delivered' | 'waiting' | 'in-progress' | 'not-started';

/** One capability of an ambition and the stage its work has reached, as
    `GET /ambitions/progress` draws it. */
export interface AmbitionProgressCapability {
  id: number;
  position: number;
  /** Its written name, or the start of its statement where it has none. */
  shortName: string;
  stage: CapabilityStage;
  /** It does not hold, open epics serve it, and every one of them waits on a person. */
  waitsOnPerson: boolean;
  /** The keys of the open epics serving it, each one of the row's `openEpics`, in that order. */
  epicKeys: string[];
  /** What it says is true, as it stands now. */
  statement: string;
  /** The colour of its dot. `stage` is how far along the work is; this is four words, hyphenated. */
  state: CapabilityState;
}

/** An ambition's figures at one instant. */
export interface AmbitionProgressNow {
  scope: number;
  delivered: number;
  remaining: number;
  paceSinceStart: number | null;
  paceRecent: number;
  likely: { from: string; to: string; basis: 'both' | 'since-start' | 'recent' } | null;
  /** `complete`, `too-early` or `no-pace`, where `likely` is null. */
  reason: string | null;
  /** With `too-early`, how many more must be delivered. */
  needs: number | null;
}

/** One epic open beneath an ambition, as `GET /ambitions/progress` draws it. */
export interface AmbitionProgressEpic {
  key: string;
  title: string;
  /** The day it was filed, `YYYY-MM-DD`, as the reader's offset draws it. */
  filedOn: string;
  statusId: number;
  statusName: string;
  waitsOnPerson: boolean;
  why: string | null;
  serves: number[];
}

/** A project's report note as its own route answers it. All three are null where none is written. */
export interface ProjectReportNote {
  /** Plain text, as stored. Never rendered as markdown or HTML. */
  note: string | null;
  writtenBy: string | null;
  writtenAt: string | null;
}

/** One known pre-existing failure a project holds. Mirrors KnownFailureDto. All text is plain; never markdown or HTML. */
export interface KnownFailure {
  id: number;
  name: string;
  summary: string;
  where: string | null;
  evidence: string;
  confirmedBy: string;
  confirmedAt: string;
  retiredBy: string | null;
  retiredAt: string | null;
  retiredNote: string | null;
}

/** What recording a known failure sends. `where` is optional. */
export interface KnownFailureInput {
  name: string;
  summary: string;
  where: string | null;
  evidence: string;
}

/** A project's report note on a progress row whose period holds the day it was written. Mirrors ProjectNoteDto. */
export interface ProjectNote {
  note: string;
  writtenBy: string;
  writtenAt: string;
}

/** How far along one ambition is, and when it is likely done at the pace so far. */
export interface AmbitionProgress {
  key: string;
  projectKey: string;
  title: string;
  startedAt: string | null;
  from: string;
  to: string;
  now: AmbitionProgressNow;
  atStart: AmbitionProgressNow;
  /** Null where `now.likely` is null. `days` is signed: positive is later. */
  moved: { kind: 'first' | 'steady' | 'sooner' | 'later'; days: number } | null;
  because: { day: string; added: number; removed: number }[];
  period: {
    delivered: { id: number; position: number; statement: string; day: string }[];
    epics: {
      key: string;
      title: string;
      closedAt: string;
      releaseNote: string | null;
      serves: number[];
      servesHolding: number[];
    }[];
    stories: { key: string; title: string; closedAt: string; epicKey: string; releaseNote: string | null }[];
  };
  deliveries: {
    day: string;
    count: number;
    capabilities: { id: number; position: number; statement: string; name: string | null }[];
    landed: { key: string; title: string }[];
  }[];
  scopeSteps: { at: string; scope: number }[];
  openEpics: AmbitionProgressEpic[];
  /** One entry per capability the ambition has now, in position order. */
  capabilities: AmbitionProgressCapability[];
  /** The first sentence of the ambition's description; empty where there is none. */
  summary: string;
  /** The instant the server read the board; the same on every row, and not `to`. */
  readAt: string;
  /** The ambition's project's report note, where it was written inside this period; absent otherwise. */
  projectNote?: ProjectNote | null;
}

/** An ambition's capabilities counted four ways, each in the first way that is
    true. The four add up to `total`. Mirrors AmbitionCapabilityCountsDto. */
export interface AmbitionCapabilityCounts {
  total: number;
  holds: number;
  inFlight: number;
  waitsOnPerson: number;
  notStarted: number;
}

/** One ambition in the report: its row on `GET /ambitions/progress`, and what
    the report adds beside it. Mirrors AmbitionReportRowDto. */
export interface AmbitionReportRow {
  progress: AmbitionProgress;
  /** The reader's day it closed, `YYYY-MM-DD`, or null where it does not stand in a terminal column. */
  finishedOn: string | null;
  capabilities: AmbitionCapabilityCounts;
  budget: IssueBudget;
  stage: AmbitionStage;
  /** Why its scope moved in the period, as a phrase ("2 capabilities were added on 8 January"); null where it did not. */
  reason: string | null;
}

/** The ambition likely to finish next. Mirrors AmbitionReportNextDto. */
export interface AmbitionReportNext {
  key: string;
  title: string;
  /** The late end of its likely range. */
  at: string;
}

/** What the report's rows add up to. Mirrors AmbitionReportTotalsDto. */
export interface AmbitionReportTotals {
  capabilities: AmbitionCapabilityCounts;
  deliveredInPeriod: number;
  openEpics: number;
  shippedEpics: number;
  shippedStories: number;
  /** Null where no unfinished ambition has a likely range. */
  next: AmbitionReportNext | null;
  spentUsd: number;
  /** The budgets added up; 0 where none has one. */
  budgetUsd: number;
  /** How many ambitions have no budget. */
  withoutBudget: number;
  /** Sessions that carried no price, over every row. */
  unpricedSessions: number;
}

/** The summary paragraph, written once for each reader. Mirrors AmbitionReportSummaryDto. */
export interface AmbitionReportSummary {
  /** Written for the client: "delivered", and no key after a title. */
  client: string;
  /** Written for the team: "hold", and the key after each title. */
  team: string;
}

/** An ambition that has not started and comes next. Mirrors AmbitionReportComingDto. */
export interface AmbitionReportComing {
  key: string;
  projectKey: string;
  title: string;
  /** `ready` or `shaping`: the report lists no other. */
  stage: AmbitionStage;
  /** How many capabilities it has. */
  capabilities: number;
  /** The first sentence of its description; empty where it has none. */
  summary: string;
}

/** The report in one read, as `GET /ambitions/report` answers it. Mirrors AmbitionReportDto. */
export interface AmbitionReport {
  to: string;
  /** The instant the server read the board; the `readAt` on every row's `progress`. */
  readAt: string;
  ambitions: AmbitionReportRow[];
  totals: AmbitionReportTotals;
  /** The ambitions that come next, none of them among `ambitions`: those ready to
      start and those being shaped, in board order. Read now, whatever the period. */
  comingUp: AmbitionReportComing[];
  /** One paragraph on where the ambitions stand; null where no ambition is counted. */
  summary: AmbitionReportSummary | null;
}

/** One thing that changed under an ambition, as `GET /ambitions/changes` tells
    it. A field a kind has no use for is null. */
export interface AmbitionChangeLine {
  kind: 'holds' | 'carved' | 'decided' | 'asked';
  at: string;
  /** The ambition it is beneath, or itself for `holds`. */
  ambitionKey: string;
  ambitionTitle: string;
  /** The issue the line is about: the ambition for `holds`. */
  issueKey: string;
  issueTitle: string;
  /** The capability's statement, for `holds`. */
  statement: string | null;
  /** What the verdict says was looked at, for `holds`. */
  lookedAt: string | null;
  /** The positions of the capabilities the epic serves, ascending, for `carved`. */
  serves: number[] | null;
  /** What the work went ahead on, for `decided`. */
  wentAheadOn: string | null;
  /** The first line of the newest question, for `asked`. */
  question: string | null;
  /** How many hold-level questions are open on the issue, for `asked`. */
  count: number | null;
}

/** Where the instant a read ran from came from: `given` when a `since` was sent, `visit` when it is the stored last
    visit, `week` when there was nothing to go on and `since` is seven days ago. */
export type ChangeBasis = 'given' | 'visit' | 'week';

/** What changed under the reader's ambitions since an instant, newest first. */
export interface AmbitionChanges {
  /** The instant the lines run from, inclusive. */
  since: string;
  basis: ChangeBasis;
  /** How many more lines there were than the read answers. */
  omitted: number;
  lines: AmbitionChangeLine[];
}

/** When one person last opened one page. */
export interface PersonVisit {
  page: string;
  visitedAt: string;
}

/** A recorded landing: the repository, and the sha the work reached the trunk at. */
export interface BallotLanding {
  canonical: string;
  sha: string;
}

/** A split a session made that no person has seen: the card on the Ballot says it. */
export interface BallotSplit {
  /** The ticket the split made, which is parked. */
  key: string;
  /** The ticket it was split from, or null where this reader cannot see it. */
  fromKey: string | null;
  by: string;
  /** How many tickets the split moved under `key`. */
  setAside: number;
  /** The one ticket the split cut in two, or absent. See BallotSplitDto.Cut. */
  cut?: BallotCut | null;
}

/** See BallotCutDto. */
export interface BallotCut {
  key: string;
  moved: number;
  total: number;
  standsAlone: string;
  commentId: number;
}

/** A parked ticket whose day to look again has come: the card on the Ballot says it. */
export interface BallotLookAgain {
  /** The ticket with the day, which is parked. */
  key: string;
  /** The day, as `yyyy-MM-dd`. */
  on: string;
  /** When it was parked. */
  parkedSince: string;
  /** How many open tickets are under it. */
  under: number;
}

/** One waiting question and the work it holds. The look-back fields are null on any other question. */
export interface BallotQuestion {
  question: Question;
  /** The issue and every issue beneath it outside a terminal or deferred column. */
  holds: number;
  /** The pictures of the issue the question is on. Empty where it links none. */
  pictures: Picture[];
  /** The recommended option's label: what the work went ahead on. */
  wentAheadOn: string | null;
  issueStatus: string | null;
  closedAt: string | null;
  /** Whether the merged route carried the issue to its column. */
  merged: boolean | null;
  landings: BallotLanding[] | null;
  /** Set where the question is on the Ballot only because a session split a ticket and nobody has seen it. */
  split: BallotSplit | null;
  /** Set where the ticket is parked and the day a person chose has come. Absent from a board that predates it. */
  lookAgain?: BallotLookAgain | null;
}

export type IssueEventKind =
  | 'created'
  | 'retitled'
  | 'redescribed'
  | 'respecified'
  | 'retyped'
  | 'status_changed'
  | 'parent_changed'
  | 'project_changed'
  | 'ready_changed'
  | 'due_changed'
  | 'asked_by_changed'
  | 'repeat_asked'
  | 'drafted'
  | 'draft_sent'
  | 'source_changed'
  | 'needs_ticket_changed'
  | 'left_out_of_report_changed'
  | 'pull_request_changed'
  | 'model_override_changed'
  | 'effort_override_changed'
  | 'planning_pick_changed'
  | 'coding_pick_changed'
  | 'assignee_changed'
  | 'priority_changed'
  | 'express_changed'
  | 'pre_approval_changed'
  | 'design_changed'
  | 'split_asked'
  | 'split_unasked'
  | 'split_declined'
  | 'local_model_changed'
  | 'title_level_changed'
  | 'category_changed'
  | 'texts_split'
  | 'split_off'
  | 'texts_put_back'
  | 'question_level_changed'
  | 'question_clock_stopped'
  | 'principle_promoted'
  | 'one_pr_changed'
  | 'runner_tags_changed'
  | 'dangerous_changed'
  | 'runner_omitted'
  | 'runner_omission_lifted'
  | 'release_note_changed'
  | 'human_note_changed'
  | 'wip_limit_changed'
  | 'dependency_added'
  | 'split_seen'
  | 'dependency_removed'
  | 'capability_added'
  | 'capability_edited'
  | 'capability_named'
  | 'capability_moved'
  | 'capability_removed'
  | 'capability_judged'
  | 'change_outcome_recorded'
  | 'change_decided'
  | 'serves_changed'
  | 'claim_taken'
  | 'claim_lapsed'
  | 'claim_released'
  | 'claim_cleared'
  | 'ordered'
  | 'merge_check_changed'
  | 'pull_request_state_changed'
  | 'build_check_changed'
  | 'trunk_fix_changed'
  | 'contribution_filed'
  | 'wip_overridden'
  | 'stalled'
  | 'stall_declined'
  | 'playbook_proposed'
  | 'held'
  | 'resumed'
  | 'commented'
  | 'messaged'
  | 'message_delivered'
  | 'asked'
  | 'answered'
  | 'look_again_changed'
  | 'imported';

/** A ticket's note on its human work. Mirrors HumanNoteDto. */
export interface HumanNote {
  do: string | null;
  minutes: number | null;
  with: string | null;
}

export interface IssueEvent {
  id: number;
  actor: string;
  kind: IssueEventKind;
  /** `{ from, to }` for an edit, a filename for an import, absent for a comment. */
  payload: { from?: unknown; to?: unknown; [key: string]: unknown } | null;
  at: string;
  /** The server's own clock when this was written, present only where a timed todo change made it differ from `at`. */
  arrivedAt?: string;
  /** The person whose conversation wrote this, by name, so the trail reads "Nimbus, for Ada". Absent for every other event. */
  for?: string;
}

/** One row of the event trail read across every issue - the same shape as
    `IssueEvent`, naming the issue it belongs to. Mirrors ActivityEventDto. */
export interface ActivityEvent extends IssueEvent {
  issueKey: string;
  /** On the activity report with `includeKeys`: the person's own key this was typed under. */
  viaKey?: string | null;
}

/** A page of `ActivityEvent`, newest first. Mirrors ActivityPageDto. There is
    no total - the page says whether there is another, not how many there
    are. */
export interface ActivityPage {
  events: ActivityEvent[];
  hasMore: boolean;
}

/** One kind of event and how many of it there were. Mirrors
    ActivityKindCountDto. */
export interface ActivityKindCount {
  kind: string;
  count: number;
}

/** One issue an actor touched over the range: the card, when they first and
    last did, how often, and what. Mirrors ActivityIssueDto. */
export interface ActivityReportIssue {
  issue: IssueCard;
  first: string;
  last: string;
  count: number;
  kinds: ActivityKindCount[];
}

/** A maximal run of the actor's events with no gap over `gap` minutes between
    two consecutive ones. Mirrors ActivitySessionDto. */
export interface ActivitySession {
  from: string;
  to: string;
  events: number;
  /** Every issue touched during the session, distinct, first-seen order. */
  issueKeys: string[];
  /** `(to - from)` plus the lead - a one-event session has `to === from` and
      is worth the lead alone. */
  estimatedMinutes: number;
}

/** The totals `sessions` add up to, beside the parameters they were computed
    with - so a page can state the rule in one sentence from the answer
    rather than from its inputs. Mirrors ActivityEstimateDto. */
export interface ActivityEstimate {
  sessions: number;
  minutes: number;
  gapMinutes: number;
  leadMinutes: number;
  windowDays: number;
}

/** One actor's events over a range. `total`, `kinds` and `issues` cover every
    event in range; `events` is the newest of them, capped, and `truncated` says
    more existed. Mirrors ActivityReportDto. */
export interface ActivityReport {
  /** The actor asked for, echoed as typed. */
  actor: string;
  from: string;
  to: string;
  total: number;
  /** Most first, then by name. */
  kinds: ActivityKindCount[];
  /** Latest activity first. */
  issues: ActivityReportIssue[];
  /** Newest first. */
  events: ActivityEvent[];
  truncated: boolean;
  /** The size the server chose for `series`: hourly over a day or less. */
  bucket: 'hour' | 'day';
  /** Minutes east of UTC the buckets were aligned to - the reader's. */
  offsetMinutes: number;
  /** One point per bucket over the window, oldest first, empty buckets
      included. */
  series: ActivitySeriesPoint[];
  /** The trail bracketed into working sessions, newest `from` first. */
  sessions: ActivitySession[];
  estimate: ActivityEstimate;
}

/** One bucket of the rate of work. `hours` counts the sessions that start in
    it; each `rolling` is the trailing mean over the window, in buckets.
    Mirrors ActivitySeriesPointDto. */
export interface ActivitySeriesPoint {
  at: string;
  events: number;
  hours: number;
  rollingEvents: number;
  rollingHours: number;
}

/** How full the WIP section is right now. Mirrors WipDto - not WipSection
    (the settings shape, with a nullable limit and no load): this one carries a
    load for every slice, whether or not it has a limit. */
export interface Wip {
  /** The counted columns, in board order. Never a deferred or terminal one. */
  statusIds: number[];
  /** Always two entries, `story,bug` then `epic`. */
  slices: WipSlice[];
  /** What each project with a decisions limit owes, owing nothing included. Absent where no project has a limit. */
  projects?: WipProject[];
}

/** What one project with a decisions limit owes a person, against that limit. Mirrors WipProjectDto. */
export interface WipProject {
  projectKey: string;
  /** Waiting questions plus pull requests waiting on an approver. */
  owed: number;
  limit: number;
  /** The issue key of each waiting question, one entry per question, so a key may repeat. */
  questions: string[];
  /** The issue key of each pull request waiting on an approver. */
  pullRequests: string[];
}

/** One slice's load against its limit, or against no limit at all. Mirrors WipSliceLoadDto. */
export interface WipSlice {
  /** The issue types this slice counts. */
  types: IssueType[];
  /** How many issues of `types` may sit across the counted columns at once, or null for no limit. */
  limit: number | null;
  /** Set where the limit is a multiple of runners: how many per runner. */
  perRunner: number | null;
  /** The runners that count right now, when `perRunner` is set. */
  runners: number | null;
  /** How many counted issues are on the board right now - inside the section, plus `claimedInbound`. */
  load: number;
  /** Of `load`, how many are outside the section but claimed and on their way in. */
  claimedInbound: number;
  /** How many issues of `types` are parked, so they do not hold a slot. */
  parked: number;
  /** The parked issues the reader may see, so it can be shorter than `parked`. */
  parkedIssues: ParkedIssue[];
}

/** One parked issue, and the reason it is parked. Mirrors ParkedIssueDto. */
export interface ParkedIssue {
  key: string;
  title: string;
  why: string;
}

/** The `409` body a move or a patch is refused with when the WIP section is
    full. Mirrors WipRefusalDto. `load` is the load *before* the move - what a
    dialog quotes as "5 of 5" - not the load an accepted override would leave.
    `keys` is set only where a project's decisions limit held the move: the
    issues whose questions or pull requests the sentence names. */
export interface WipRefusal {
  error: string;
  load: number;
  limit: number;
  keys?: string[];
}

export interface Board {
  statuses: Status[];
  issues: IssueCard[];
  /** How full the WIP section is, or null/undefined only where no column is
      flagged - present, with both slices' limits null, wherever a column is
      flagged but no limit has been typed. Optional so existing Board fixtures
      still type-check; the server always sends the key. */
  wip?: Wip | null;
  /** The horizon itself, so the client can say so. Null exactly where the fold
      is off, never wherever it is merely missing - a done card stays on the
      board forever only when an operator set this to 0. */
  doneHorizonHours?: number | null;
  /** The stories the horizon folded out of `issues`: closed before the
      cutoff, in a terminal column, whose parent epic is still on the board
      and not deferred - an epic in a deferred column drops its stories too.
      So an epic card can count them. Optional so existing Board fixtures
      still type-check; the server always sends the list, never null. */
  pastHorizon?: IssueCard[];
  /** Each column's normal stay - the 90th percentile over the last 30 days - or
      null where the column has too few finished stays. Optional so fixtures
      type-check. */
  normals?: ColumnNormal[];
  /** The server's own clock at the read. A card's time in its column is worked
      out against this, so a skewed browser clock cannot disagree with `aged`. */
  at?: string;
  /** How many cards each terminal column holds inside the horizon, one entry
      for every terminal column of every project that has a card there. Sent
      only for a limited read (`?terminalCards=`), so a client handed the
      newest cards alone can still say how many the column holds in all.
      Undefined on a whole-board read. */
  terminalCounts?: TerminalCount[];
  /** How many cards each limited column (not terminal, not deferred, not WIP,
      not pressed with "Show all") holds, one entry for every such column of
      every project that has a card there, counted before the cut. Sent only
      where `columnCards` was asked; undefined otherwise. */
  columnCounts?: TerminalCount[];
  /** An epic's key to the number of its stories the limit left out of `issues`
      and `pastHorizon`; an epic with none left out has no entry. Sent only
      for a limited read. */
  trimmedStories?: Record<string, number>;
  /** How many parked cards each column holds, per project. Sent only where `parked=counts` or `parked=cards`
      was asked, and then the parked cards are left out of `issues`, of each column's cut and of `columnCounts`. */
  parkedCounts?: TerminalCount[];
  /** The parked cards, in the board's own order, each column's share cut at `columnCards` unless `fullColumns` names
      it. Sent only where `parked=cards` was asked. A story its epic draws as a dot comes with a parked epic, whole. */
  parkedCards?: IssueCard[];
}

/** Which pause holds a parked ticket: the project's is named first, then the ticket's own, then an ancestor's. */
export type ParkedPause = 'project' | 'own' | 'ancestor';

/** Why a ticket is parked: paused, and standing in a column the board draws that is not a done column. Mirrors ParkedDto. */
export interface Parked {
  pause: ParkedPause;
  /** The ancestor's key where the pause is an ancestor's and the reader may see it; otherwise null. */
  from: string | null;
  /** When that pause began, ISO 8601, and never before the ticket was filed. */
  since: string;
  /** Who set it, a name, or null where nobody is recorded or the ancestor is not the reader's to see. */
  by: string | null;
  /** The question it waits for, where its pause was made by a split that named one. Both fields are null where the reader may not see the ticket the question is asked on. Mirrors ParkedWaitsForDto. */
  waitsFor?: ParkedWaitsFor | null;
  /** The day a person means to look at it again, a bare `yyyy-MM-dd`. Set on a ticket's own pause that waits for a question, and read on the tickets that pause covers. */
  lookAgainOn?: string | null;
}

/** The question a parked ticket waits for, and the ticket it is asked on. */
export interface ParkedWaitsFor {
  issueKey: string | null;
  body: string | null;
  /** The newest answer to the question, or null/undefined where it is still open. Mirrors ParkedAnsweredDto. */
  answered?: ParkedAnswered | null;
}

/** The newest answer to a parked ticket's question. `by` and `body` are null where the reader may not see the ticket the question is asked on; `at` always leaves. */
export interface ParkedAnswered {
  at: string;
  by: string | null;
  body: string | null;
}

/** One split of a ticket, read off history. `to`: this ticket stayed and the rest waits in `otherKey`. `from`: this ticket is the rest. Mirrors SplitLineageDto. */
export interface SplitLineage {
  kind: 'to' | 'from';
  /** ISO 8601. */
  at: string;
  /** The other half, or null where the reader may not see it. */
  otherKey: string | null;
}

/** Whether open human work is ready: not paused, no start date ahead and
    nothing waited on. A pause is read off `Parked`. Mirrors HumanWorkStateDto. */
export interface HumanWorkState {
  ready: boolean;
  /** The issue's own start date while it is still ahead, else null. See `Moment` in lib/schedule.ts. */
  startsAt: string | null;
  /** The keys of the open issues it waits on - its own, or the nearest ancestor's - that the reader may see. */
  waitsOn: string[];
  /** The ancestor whose dependencies these are; null where they are the issue's own, or the reader may not see it. */
  waitsOnFrom: string | null;
  /** It also waits on an issue the reader may not see. */
  waitsOnBeyondScope: boolean;
}

/** One terminal column's card count for one project, as `Board.terminalCounts`
    carries it. */
export interface TerminalCount {
  statusId: number;
  projectKey: string;
  count: number;
}

export interface ColumnNormal {
  statusId: number;
  seconds: number | null;
}

// ---- The importer ----

/** How far along an imported node is, before the board matches it to a column.
    Mirrors PlanState in Dtos.cs; the names are the enum's, serialized as
    strings by the API's JsonStringEnumConverter. */
export type PlanState = 'Todo' | 'InProgress' | 'Done';

export interface ParsedTask {
  title: string;
  description: string;
  state: PlanState;
}

export interface ParsedStory {
  title: string;
  description: string;
  state: PlanState;
  tasks: ParsedTask[];
}

/** One uploaded plan, as the issues it would become. Handed back by the
    preview and handed in again unchanged, so what was approved on screen is
    what gets written. */
export interface ParsedEpic {
  filename: string;
  title: string;
  description: string;
  state: PlanState;
  stories: ParsedStory[];
}

/** One plan typed straight into the page instead of uploaded. The title plays
    the part a filename plays for an upload: the provenance every issue carries,
    and the epic's title when the body has no `#` heading of its own. */
export interface PastedPlan {
  title: string;
  body: string;
}

export interface ImportRequest {
  projectId: number;
  docs: ParsedEpic[];
}

export interface ImportedEpic {
  filename: string;
  key: string;
  title: string;
  storyCount: number;
  taskCount: number;
}

export interface ImportResult {
  epics: ImportedEpic[];
  issueCount: number;
}

// ---- Requests ----

export interface ProjectCreateRequest {
  key: string;
  name: string;
  color?: string | null;
  icon?: string | null;
}

/** Both optional, and `key` is the expensive one: it rekeys every issue in the
    project and leaves every AER-12 written elsewhere pointing at nothing. The
    speed bump in front of it is ProjectsPage's, not the API's. */
export interface ProjectPatchRequest {
  name?: string | null;
  key?: string | null;
  color?: string | null;
  icon?: string | null;
}

export interface ProjectLandingWriteRequest {
  landing?: 'pull-request' | 'trunk' | null;
  checksRequired?: boolean | null;
  updateBeforeMerge?: boolean | null;
  onePullRequest?: boolean | null;
  autoHealBugEnabled?: boolean | null;
  autoHealBugPriority?: string | null;
  autoHealBugPreApproval?: string | null;
  autoHealBugStatusId?: string | null;
  autoHealBugModel?: string | null;
  autoHealBugEffort?: string | null;
}

export interface ProjectRepoSourcedWriteRequest {
  repoSourced: boolean;
}

/** A write to whether a project binds the tracker's own repository. See ProjectBindsTrackerWriteRequest (Hatch.Contracts). */
export interface ProjectBindsTrackerWriteRequest {
  bindsTracker: boolean;
}

/** A write to whether a project shows stories on their epics. See ProjectStoriesOnEpicsWriteRequest (Hatch.Contracts). */
export interface ProjectStoriesOnEpicsWriteRequest {
  storiesOnEpics: boolean;
}

/** A write to whether a green check approves a pull request's merge. See ProjectCheckApprovesMergeWriteRequest (Hatch.Contracts). */
export interface ProjectCheckApprovesMergeWriteRequest {
  checkApprovesMerge: boolean;
}

/** A write to whether a no-code declaration closes the ticket. See ProjectNoCodeClosesWriteRequest (Hatch.Contracts). */
export interface ProjectNoCodeClosesWriteRequest {
  noCodeCloses: boolean;
}

/** A write to whether runners work a contribution's branch. See ProjectRunnersWorkContributionsWriteRequest (Hatch.Contracts). */
export interface ProjectRunnersWorkContributionsWriteRequest {
  runnersWorkContributions: boolean;
}

/** A write to whether outside pull requests are filed as contributions. See ProjectFilesContributionsWriteRequest (Hatch.Contracts). */
export interface ProjectFilesContributionsWriteRequest {
  filesContributions: boolean;
}

/** A write to whether a project allows unsigned commits. See ProjectAllowsUnsignedCommitsWriteRequest (Hatch.Contracts). */
export interface ProjectAllowsUnsignedCommitsWriteRequest {
  allowsUnsignedCommits: boolean;
}

/** A write to whether a project files bugs for second tries. See ProjectFilesSecondTryTicketsWriteRequest (Hatch.Contracts). */
export interface ProjectFilesSecondTryTicketsWriteRequest {
  filesSecondTryTickets: boolean;
}

export interface ProjectKeysPickModelsWriteRequest {
  keysPickModels: boolean;
}

/** A write to a project's decisions limit; null clears it. See ProjectDecisionsLimitWriteRequest (Hatch.Contracts). */
export interface ProjectDecisionsLimitWriteRequest {
  decisionsLimit: number | null;
}

/** A write to a project's shaping daily limit, 1 to 100. See ProjectShapingWriteRequest (Hatch.Contracts). */
export interface ProjectShapingWriteRequest {
  dailyLimit: number;
}

/** A write to how many of a project's areas climb at once, 1 to 100. See ProjectClimbsWriteRequest (Hatch.Contracts). */
export interface ProjectClimbsWriteRequest {
  atOnce: number;
}

/** A write to how many pitches a day an agent's yes may start, 0 to 100. See ProjectAgentAllowanceWriteRequest (Hatch.Contracts). */
export interface ProjectAgentAllowanceWriteRequest {
  perDay: number;
}

/** A write to a project's question clock; everything null clears it. See ProjectQuestionClockWriteRequest (Hatch.Contracts). */
export interface ProjectQuestionClockWriteRequest {
  easyMinutes: number | null;
  hardMinutes: number | null;
  /** The level for an easy question, and for a hard one too where hardLevel is left out. */
  level: 'build' | 'merge' | null;
  /** The level for a hard question. */
  hardLevel?: 'build' | 'merge' | null;
  /** The away pair; the write is the whole setting, so leaving these out clears them. */
  awayEasyMinutes?: number | null;
  awayHardMinutes?: number | null;
}

/** A write to the one-pull-request policy. See ProjectOnePrPolicyWriteRequest (Hatch.Contracts). */
export interface ProjectOnePrPolicyWriteRequest {
  policy: OnePullRequestPolicy;
}

/** A write to a project's level. See ProjectPriorityWriteRequest (Hatch.Contracts). */
export interface ProjectPriorityWriteRequest {
  priority: ProjectPriority;
}

/** The answer to a ProjectBindsTrackerWriteRequest: the project as written, and
    the key of the project the flag was taken from, or null if from none. */
export interface ProjectBindsTrackerResponse {
  project: Project;
  clearedKey: string | null;
}

/** A write to a project's reflection cadence; null is off. See ProjectReflectionWriteRequest (Hatch.Contracts). */
export interface ProjectReflectionWriteRequest {
  cadenceDays: number | null;
}

/** Where one project's feed stands: the verdict sentence, and what it was made from. See ProjectFeedStandingDto (Hatch.Contracts). */
export interface ProjectFeedStanding {
  projectId: number;
  projectKey: string;
  /** Null where the feed is off. */
  floor: number | null;
  count: number;
  kind: 'off' | 'atFloor' | 'open' | 'limitReached' | 'noRow' | 'due';
  sentence: string;
  openKey: string | null;
  nextMayFileAt: string | null;
}

/** Where one project's screening stands: the verdict sentence, and what it was made from. See ProjectScreeningStandingDto (Hatch.Contracts). */
export interface ProjectScreeningStanding {
  projectId: number;
  projectKey: string;
  /** Whether runners read pitches from outside. */
  on: boolean;
  /** Pitches a screening may still be handed: the project's own, and those from outside while `on`. */
  unread: number;
  kind: 'off' | 'clear' | 'open' | 'limitReached' | 'noRow' | 'due';
  sentence: string;
  openKey: string | null;
  nextMayFileAt: string | null;
}

/** A write to a project's feed; a null floor turns it off and ignores the rest. See ProjectFeedWriteRequest (Hatch.Contracts). */
export interface ProjectFeedWriteRequest {
  floor: number | null;
  batchSize?: number;
  columnIds?: number[];
  brief?: string;
  dailyLimit?: number;
}

/** A write to whether runners read a project's pitches. See ProjectScreeningWriteRequest (Hatch.Contracts). */
export interface ProjectScreeningWriteRequest {
  on: boolean;
}

/** A write to which runners may be handed a project's work. See ProjectRunnerTagsWriteRequest (Hatch.Contracts). */
export interface ProjectRunnerTagsWriteRequest {
  tags: string[];
}

/** Mirrors RunnerTagSourceDto. kind: 'project' means key is the project's
    key; kind: 'issue' means key is the ancestor issue's. */
export interface RunnerTagSource {
  kind: 'project' | 'issue';
  /** Blank where `beyondScope`. */
  key: string;
  tags: string[];
  /** The ancestor is in a project the reader's scope does not hold: the tags
      still apply and the key is blank. Absent is false. */
  beyondScope?: boolean;
}

/** Mirrors IssueRunnerTagsWriteRequest. */
export interface IssueRunnerTagsWriteRequest {
  tags: string[];
}

/** Mirrors NoCodeRequest. */
export interface NoCodeRequest {
  reason: string | null;
}

/** Mirrors DangerousRequest. */
export interface DangerousRequest {
  reason: string;
}

/** One runner kept off an issue. `fromKey` is the ancestor the omission comes
    from; null is the issue's own row. Mirrors RunnerOmissionDto. */
export interface RunnerOmission {
  runner: string;
  reason: string | null;
  by: string;
  at: string;
  /** Blank where `beyondScope`; null is the issue's own row. */
  fromKey: string | null;
  /** The ancestor is in a project the reader's scope does not hold: the
      omission still applies and the key is blank. Absent is false. */
  beyondScope?: boolean;
}

/** Mirrors OmitRunnerRequest. */
export interface OmitRunnerRequest {
  reason: string | null;
}

/** A write to the runner tags a column requires. See StatusRunnerTagsWriteRequest (Hatch.Contracts). */
export interface StatusRunnerTagsWriteRequest {
  tags: string[];
}

export interface StatusCreateRequest {
  name: string;
  sortOrder?: number | null;
  isTerminal?: boolean | null;
  isDeferred?: boolean | null;
  color?: string | null;
}

export interface StatusPatchRequest {
  name?: string | null;
  sortOrder?: number | null;
  isTerminal?: boolean | null;
  isDeferred?: boolean | null;
  color?: string | null;
}

export interface IssueCreateRequest {
  projectId: number;
  type: IssueType;
  title: string;
  description?: string | null;
  parentKey?: string | null;
  readyAt?: string | null;
  dueAt?: string | null;
  /** A story only; left out for any other type, which the server refuses it on. */
  onePr?: 'on' | 'off' | 'inherit' | null;
  /** Left out for Inherit, the dialog's starting step, which the server
      reads as no setting. Normal is sent as `normal`. */
  priority?: 'normal' | 'expedited' | 'emergency' | 'low' | 'economy' | 'paused' | null;
  /** Left out for Inherit, the dialog's starting step, the same reason
      `priority` is left out for Inherit. None is sent as `none`. */
  preApproval?: 'none' | 'express' | 'preapproved' | null;
  /** Left out for Tidy, the dialog's starting level - the server refuses the
      field's raw presence from a key even as `tidy` (see CreateLevelRefusal). */
  titleLevel?: TitleLevel | null;
  /** Left out until the category is pressed, so the server's own rule decides:
      Bug for a bug, else the parent's, else None. */
  category?: Category | null;
  /** The column the issue starts in. Left out for the leftmost, the dialog's
      starting step, which is where the server files an issue that names none. */
  statusId?: number | null;
  /** Left out for Inherit, the dialog's starting step - the server refuses the
      field's raw presence from a key even as `inherit` (see CreateLevelRefusal). */
  humanWork?: HumanWork | null;
  /** Left out unless `true`, the dialog's starting step is No - the server
      refuses the field's raw presence from a key even as `false` (see
      CreateLevelRefusal). */
  design?: boolean | null;
}

/** Null leaves a field alone. An empty `parentKey`, `readyAt`, `dueAt` or
    `pullRequestUrl` clears it - see IssuePatchRequest in Dtos.cs for why the
    empty string carries that meaning. */
export interface IssuePatchRequest {
  title?: string | null;
  description?: string | null;
  specification?: string | null;
  type?: IssueType | null;
  statusId?: number | null;
  parentKey?: string | null;
  /** The issue this one was filed from, provenance only. `''` clears it, the
      same way `parentKey` does. */
  filedFromKey?: string | null;
  readyAt?: string | null;
  dueAt?: string | null;
  /** An absolute http(s) URL, or `''` to take the issue off the one it holds.
      Anything else is refused with a sentence - the field's only job is to be
      clicked. */
  pullRequestUrl?: string | null;
  projectId?: number | null;
  moveDescendants?: boolean | null;
  /** `feature`, `bug` or `none`; anything else is refused. Setting the one it
      holds writes nothing. A key may send it. */
  category?: Category | null;
  /** `true` to move into a full WIP section anyway - a person's call, and a
      key sending it is refused with `403`, whatever the load. */
  wipOverride?: boolean;
}

/** What one issue overrides its playbooks with. Null leaves a field alone and
    `''` hands it back to the playbook, as everywhere else in Hatch.

    Its own request because it is its own route: setting one is closed to an API
    key, since an override is a playbook's power routed through another table -
    see IssuePlaybookController. */
export interface IssuePlaybookRequest {
  model?: string | null;
  effort?: string | null;
}

/** Set, change or clear an issue's picks. A field left out is left alone, and "" clears it. */
export interface IssuePicksRequest {
  planningModel?: string;
  planningEffort?: string;
  codingModel?: string;
  codingEffort?: string;
}

/** How many of an epic's stories may run at once. Null leaves it alone and
    `''` clears it to no limit, the same bulk rule every
    other clearable field in Hatch follows.

    Its own request because it is its own route: setting one is closed to an
    API key, for IssuePlaybookRequest's reason - see IssueWipLimitController. */
export interface IssueWipLimitRequest {
  limit: string;
}

/** One edge: this issue waits on `dependsOnKey`. Open to an API key, unlike
    IssuePlaybookRequest - an edge is a statement about the work rather than
    about an agent's budget. See IssueDependenciesController. */
export interface IssueDependencyRequest {
  dependsOnKey: string;
}

/** A filter, as the search endpoint reads it. Every field is optional and they
    combine with AND; `parentKey: ''` is the one that cannot be said any other
    way - "no parent at all". */
export interface IssueSearch {
  /** One project, several (repeated once per id), or every project when absent. */
  projectId?: number | number[] | null;
  type?: IssueType | null;
  statusId?: number | null;
  parentKey?: string | null;
  ancestorKey?: string | null;
  text?: string | null;
}

/** Which parts of an issue held the words searched for - mirrors SearchHitDto
    (src/Hatch.Contracts/Dtos.cs), in this order and no other. */
export type SearchMatch = 'title' | 'previous-title' | 'description' | 'specification' | 'comment' | 'work-log';

/** One hit from GET /api/search - mirrors SearchHitDto field for field.
    `previousTitles` is newest first, and is sent whenever the issue was ever
    retitled - whether or not a previous title matched the search. */
export interface SearchHit {
  card: IssueCard;
  createdAt: string;
  closedAt: string | null;
  matched: SearchMatch[];
  previousTitles: string[];
}

/** A page of search results - mirrors SearchDto. */
export interface SearchResult {
  total: number;
  hits: SearchHit[];
  /** How the server read `q`; null when `q` was blank. */
  readAs: 'hql' | 'text' | null;
  /** Why `q` was not read as HQL, where it opened like it was; otherwise null. */
  hqlHint: string | null;
}

/** One row of GET /api/go-to - mirrors GoToRowDto: an issue a typed number or key
    names, with its column, so the console can draw it without a card. */
export interface GoToRowDto {
  key: string;
  projectKey: string;
  number: number;
  type: string;
  title: string;
  /** Outside the projects asked for, and listed because its whole key was typed. */
  outOfScope: boolean;
  statusId: number;
  statusName: string;
  /** The column's colour, as #rrggbb. */
  statusColor: string;
  /** When anything last happened on the issue, ISO 8601: the order the server lists rows in. */
  activityAt: string;
}

/** The server's answer to a go-to query - mirrors GoToDto. There is no total:
     `more` says rows were left out past the limit. */
export interface GoToAnswer {
  rows: GoToRowDto[];
  more: boolean;
}

// ---- Dreams ----

/** One dream: a line somebody wanted said, leaning toward a project or loose.
    Mirrors DreamDto. */
export interface Dream {
  id: number;
  body: string;
  author: string;
  source: string | null;
  projectId: number | null;
  projectKey: string | null;
  createdAt: string;
  updatedAt: string;
  /** The keys of the issues that drew on this dream. Never null. */
  wovenInto: string[];
  /** The keys of the issues this dream was remanded from, the root first. Never null. */
  remandedFrom: string[];
}

// ---- Lists ----

/** One of the caller's lists, as `GET /api/lists` answers it. Mirrors ListDto. */
export interface List {
  key: string;
  name: string;
  createdAt: string;
  members: ProjectMember[];
  myRole: string;
}

/** `POST /api/lists/{key}/todos`, the fields Pull in sends. */
export interface PullInRequest {
  title: string;
  filedFromKey: string;
}

// ---- Capabilities ----

/** Whether a capability holds, as of a sha. Mirrors CapabilityVerdictDto. */
export interface CapabilityVerdict {
  id: number;
  capabilityId: number;
  verdict: 'holds' | 'does_not_hold' | 'cannot_tell';
  lookedAt: string;
  sha: string;
  author: string;
  at: string;
}

/** One capability of an ambition: what must be true, and how anyone would
    tell. Mirrors CapabilityDto. */
export interface Capability {
  id: number;
  position: number;
  statement: string;
  howToTell: string;
  /** The short name as written: one line, at most 60 characters. Null where none was written. */
  name: string | null;
  /** Never blank: the written name, or where there is none, the start of the statement. */
  shortName: string;
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  /** The newest verdict's word, or `not_checked` with none. Derived on read. */
  state: 'holds' | 'does_not_hold' | 'cannot_tell' | 'not_checked';
  newestVerdict: CapabilityVerdict | null;
  /** The keys of every epic that serves this capability, in key order. */
  servedBy: string[];
  /** The area it sits in, or absent where it sits in none. Set exactly when `level` is. */
  areaId?: number | null;
  /** The area's full name: an area under another names the one above it first, `Alerts › Email alerts`. */
  areaName?: string | null;
  /** The readiness level it is written at, 1 to 9. */
  level?: number | null;
}

/** What POST .../capabilities takes to add one. Mirrors CapabilityCreateRequest. */
export interface CapabilityCreateRequest {
  statement: string;
  howToTell: string;
  /** Optional short name; left out or blank, the capability has none. */
  name?: string;
  /** Places it in an area; set with `level`. A person's call: a key that sends either is refused. */
  areaId?: number | null;
  level?: number | null;
}

/** What PATCH .../capabilities/{id} takes to edit one - either line, or both.
    Mirrors CapabilityPatchRequest. */
export interface CapabilityPatchRequest {
  statement?: string;
  howToTell?: string;
  /** Left out, the name is left alone; `""` clears it. */
  name?: string;
  /** Sent, the two go together: both set places or moves it, both null takes it out of its area. */
  areaId?: number | null;
  level?: number | null;
}

/** The order PUT .../capabilities/order writes: every capability id, once,
    in the order wanted. Mirrors CapabilityOrderRequest. */
export interface CapabilityOrderRequest {
  ids: number[];
}

/** One verdict within a pass. Mirrors AmbitionPassVerdictDto. */
export interface AmbitionPassVerdict {
  id: number;
  capabilityId: number;
  position: number;
  statement: string;
  verdict: 'holds' | 'does_not_hold' | 'cannot_tell';
  lookedAt: string;
  sha: string;
  author: string;
  at: string;
  /** Whether this verdict's word differs from the one the next older pass
      gave the same capability. */
  changed: boolean;
}

/** One pass at an ambition: a work log row that ran from the implementation
    column, with the verdicts it recorded and the comments said while it ran -
    or, with `rowId` null, one verdict recorded with no pass around it.
    Mirrors AmbitionPassDto. */
export interface AmbitionPass {
  rowId: number | null;
  sessionId: string | null;
  startedAt: string;
  endedAt: string;
  title: string | null;
  summary: string | null;
  canRecordVerdicts: boolean;
  sha: string | null;
  verdicts: AmbitionPassVerdict[];
  comments: Comment[];
}

/** A capability no ambition drives: it belongs to its project alone, so it has
    no place in a list. Mirrors CapabilityDto from the project's loose read. */
export type LooseCapability = Omit<Capability, 'position'> & {
  position: null;
  projectId: number;
  ambitionKey: null;
};

/** One capability an issue serves, with the ambition it belongs to. Mirrors
    ServedCapabilityDto. */
export interface ServedCapability {
  /** The ambition that drives it; null for a loose capability of the project. */
  ambitionKey: string | null;
  capabilityId: number;
  /** Its place under the ambition; null for a loose capability. */
  position: number | null;
  statement: string;
  state: 'holds' | 'does_not_hold' | 'cannot_tell' | 'not_checked';
  projectKey: string;
}

/** One event within a change: an added, changed or removed capability. The
    before and after fields are null on the side that does not apply - an
    add has no before, a removal no after - and both are null where the
    payload will not parse, a tolerant read rather than a failed one. Mirrors
    ChangeEntryDto. */
export interface ChangeEntry {
  eventId: number;
  kind: 'added' | 'changed' | 'removed';
  capabilityId: number | null;
  position: number | null;
  statementBefore: string | null;
  howToTellBefore: string | null;
  statementAfter: string | null;
  howToTellAfter: string | null;
  actor: string;
  at: string;
}

/** A person's decision on a recorded outcome. Mirrors ChangeDecisionDto. */
export interface ChangeDecision {
  decision: 'shelve' | 'keep';
  decidedBy: string;
  decidedAt: string;
}

/** One epic's outcome on one change - whether its work carries on, was not
    touched, or now serves nothing, and why. Mirrors ChangeOutcomeDto. */
export interface ChangeOutcome {
  id: number;
  changeEventId: number;
  epicKey: string;
  epicTitle: string;
  /** The epic's column now, by name - an outcome is a record; the column
      stays the board's. */
  epicColumn: string;
  outcome: 'carries_on' | 'not_touched' | 'serves_nothing';
  why: string;
  recordedBy: string;
  recordedAt: string;
  decision: ChangeDecision | null;
}

/** One change to an ambition's capabilities: every added, edited or removed
    event newer than the last change worked out, up to and including the
    event that named it. Mirrors ChangeDto. */
export interface AmbitionChange {
  id: number;
  savedAt: string;
  workedOut: boolean;
  workedOutAt: string | null;
  entries: ChangeEntry[];
  outcomes: ChangeOutcome[];
}

/** A person's decision on one outcome. Mirrors ChangeDecisionRequest. */
export interface ChangeDecisionRequest {
  decision: 'shelve' | 'keep';
}

/** What it takes to remand an issue to a dream. Mirrors DreamRemandRequest. */
export interface DreamRemandRequest {
  /** The deferred column the issue, and whatever `keys` names, goes to. */
  statusId: number;
  /** The descendants to take along - named, never expanded server-side. */
  keys?: string[];
}

/** What a remand did. Mirrors DreamRemandResultDto. */
export interface DreamRemandResult {
  dream: Dream;
  /** The keys that moved into the column, the root among them when it did. */
  changed: string[];
  /** The keys left where they were. */
  unchanged: string[];
}

// ---- Split ----

/** A ticket in a split plan. Mirrors SplitTicketDto. */
export interface SplitTicket {
  key: string;
  type: string;
  title: string;
  parentKey: string | null;
  /** The name of the column it is in, which a split does not change. */
  status: string;
  /** The ticket whose move makes this one move; null for a blocked one, one that only follows its parent, and one that stays. */
  waitsOn: string | null;
}

/** A story cut in two. Mirrors SplitCutDto. */
export interface SplitCut {
  key: string;
  title: string;
  /** The direct children that move, whole or in part. */
  goes: string[];
  /** The direct children that stay, whole or in part. */
  stays: string[];
}

/** A ticket that waits on one that moves, or on the split ticket. Mirrors SplitWaiterDto. */
export interface SplitWaiter {
  key: string;
  title: string;
  waitsOn: string;
}

/** A ticket that cannot move on its own, and why. Mirrors SplitStuckDto. */
export interface SplitStuck {
  key: string;
  title: string;
  why: string;
}

/** How a ticket would be split at its blocker. Mirrors SplitPlanDto. Writes nothing. */
export interface SplitPlan {
  /** The ticket being split, or null where the reader may not see it. */
  key: string | null;
  moves: SplitTicket[];
  cuts: SplitCut[];
  stays: SplitTicket[];
  done: number;
  elsewhere: SplitWaiter[];
  waitOnEpic: SplitWaiter[];
  /** Listed only where no blocked ticket was named. */
  stuck: SplitStuck[];
  hidden: number;
  /** Nothing is done and no open ticket would stay. */
  whole: boolean;
  title: string | null;
  closes: string | null;
  refusal: string | null;
  stamp: string;
  /** The opened ticket's acceptance criteria. Present where it has nothing under it, absent or null where it does. */
  criteria?: { number: number; text: string }[] | null;
}

/** What the plan is read for: the tickets that cannot be finished, and the ones kept back. */
export interface SplitPlanParams {
  blocked: string[];
  stays: string[];
}

/** What a person asks the split to do. Mirrors SplitRequest. */
export interface SplitRequest {
  blocked?: string[];
  stays?: string[];
  questionId?: number | null;
  question?: string | null;
  title?: string | null;
  stamp: string;
  notWaiting?: string[];
  whole: boolean;
  /** A day to look at the parked ticket again, as `yyyy-MM-dd`; left out where none was chosen. */
  lookAgainOn?: string | null;
}

/** What a split did. Mirrors SplitResultDto. */
export interface SplitResult {
  key: string;
  newKey: string;
  title: string;
  moved: string[];
  second: { key: string; newKey: string }[];
  questionId: number | null;
  whole: boolean;
}

/** A page of dreams, and how many matched before paging. Mirrors DreamsPageDto. */
export interface DreamsPage {
  dreams: Dream[];
  total: number;
}

// ---- Pitches ----

/** Where a pitch came from. */
export type PitchSourceKind = 'brainstorm' | 'person' | 'key' | 'outside';

/** Where a pitch stands. */
export type PitchState = 'waiting' | 'turned_down' | 'filed';

/** One call made on a pitch. Mirrors PitchVerdictDto. */
export interface PitchVerdict {
  id: number;
  actor: string;
  byKey: boolean;
  call: 'yes' | 'yes_design' | 'no';
  reason: string | null;
  at: string;
  /** The issue the call says the pitch repeats, or null. */
  sameAsKey: string | null;
  /** Whether this is a key's call that started the pitch on the project's agent allowance; absent on an older server. */
  started?: boolean;
}

/** How many keys' latest call on a pitch is each of the three. A person's call is never counted. Mirrors PitchAgentsDto. */
export interface PitchAgents {
  yes: number;
  yesDesign: number;
  no: number;
}

/** The orders the pitch list takes; none is waiting first, then the decided. */
export type PitchOrder = 'oldest' | 'agents' | 'asked';

/** A pitch named from another pitch: the link between a seed and the pitch that drew on it. Mirrors PitchLinkDto. */
export interface PitchLink {
  id: number;
  title: string;
  source: string;
  state: PitchState;
  /** The issue a yes filed; null until then. */
  issueKey: string | null;
}

/** An idea put to a project for a yes or a no. Mirrors PitchDto. */
/** The area a yes made from a pitch. Mirrors PitchAreaDto. */
export interface PitchArea {
  id: number;
  name: string;
}

export interface Pitch {
  id: number;
  projectId: number;
  projectKey: string;
  title: string;
  body: string;
  sourceKind: PitchSourceKind;
  /** The brainstorm's key for a brainstorm, the sender's source name for outside, else the name of who filed it. */
  source: string;
  filedBy: string;
  filedByKey: boolean;
  state: PitchState;
  /** How many times the idea has been put; 1 unless a repeat was sent in bulk. */
  asked: number;
  /** The issue a yes filed; null until then, and where the yes made an area. */
  issueKey: string | null;
  /** The area a yes made, in a project with a ladder. */
  area?: PitchArea | null;
  /** Whether the project has a ladder, so a yes makes an area. Only the single read says. */
  hasLadder?: boolean | null;
  createdAt: string;
  updatedAt: string;
  /** Newest first. Null on a list and on the create's 201. */
  verdicts: PitchVerdict[] | null;
  /** Whether the caller may make the call. Null on a list and on the create's 201. */
  canFile: boolean | null;
  /** What the keys think; null only on an older read. */
  agents: PitchAgents | null;
  /** The seeds this pitch drew on; null only on an older server. */
  drewOn?: PitchLink[] | null;
  /** The pitches that drew on this one; null only on an older server. */
  drawnOnBy?: PitchLink[] | null;
}

/** A page of pitches, and how many matched before paging. Mirrors PitchesPageDto. */
export interface PitchesPage {
  pitches: Pitch[];
  total: number;
}

/** How many pitches wait under one source. An outside pitch is counted under its `source`; each other kind under its kind, with `source` null. Mirrors PitchSourceCountDto. */
export interface PitchSourceCount {
  sourceKind: PitchSourceKind;
  source: string | null;
  count: number;
}

/** The waiting pitches counted by source, most first, empty groups absent. Mirrors PitchSourcesDto. */
export interface PitchSources {
  sources: PitchSourceCount[];
}

/** A call on a pitch: `yes`, `yes_design` or `no`, with an optional reason of at most 500 characters. */
export interface PitchVerdictRequest {
  call: 'yes' | 'yes_design' | 'no';
  reason?: string | null;
  /** The key of an issue the pitch repeats, if it does. */
  sameAsKey?: string | null;
}

/** What it takes to file a pitch. Mirrors PitchCreateRequest. */
export interface PitchCreateRequest {
  projectId: number;
  title: string;
  body: string;
  /** A brainstorm in the same project the pitch came from. */
  brainstormKey?: string;
  /** Outside pitches in the same project this one drew on. */
  seedIds?: number[];
}

/** What it takes to add a dream. Mirrors DreamCreateRequest. */
export interface DreamCreateRequest {
  body: string;
  source?: string | null;
  projectId?: number | null;
}

/** The four ways a weave press can draw its epic - mirrors DreamWeave.Modes. */
export type WeaveMode = 'seed' | 'pressing' | 'common' | 'next';

/** What it takes to press a weave. Mirrors DreamWeaveRequest. */
export interface DreamWeaveRequest {
  projectId: number;
  mode: WeaveMode;
  seed?: string;
  dreamIds?: number[];
}

/** What it takes to press a shaping: words, the dreams it is shaped from and
    the uploaded files it links. Mirrors DreamShapeRequest, which answers the
    draft ambition as an Issue. */
export interface DreamShapeRequest {
  projectId: number;
  words?: string;
  dreamIds?: number[];
  attachmentIds?: string[];
}

/** What it takes to edit a dream. Every field is independently
    present-or-absent - DreamsController.EditDream reads a raw JsonElement,
    so there is no server-side DTO this mirrors. */
export interface DreamPatchRequest {
  body?: string;
  source?: string | null;
  projectId?: number | null;
}

/** One edit for many issues. Null leaves a field alone and `''` clears it, the
    same way a single-issue patch reads them. Title and description are
    deliberately absent: they describe one issue. */
export interface IssueBulkEditRequest {
  keys: string[];
  type?: IssueType | null;
  statusId?: number | null;
  parentKey?: string | null;
  readyAt?: string | null;
  dueAt?: string | null;
  projectId?: number | null;
  moveDescendants?: boolean | null;
  /** An issue's own setting by name, `inherit` included. Never `''`: the route refuses it. */
  priority?: PriorityOwn | null;
  preApproval?: PreApprovalOwn | null;
  humanWork?: HumanWork | null;
  /** `feature`, `bug` or `none`. A key may send it. */
  category?: Category | null;
}

export interface IssueBulkFailure {
  key: string;
  reason: string;
}

export interface IssueBulkRekeyed {
  from: string;
  to: string;
}

export interface IssueBulkResult {
  /** The keys that actually moved. */
  changed: string[];
  /** Keys that matched but already held every named value - re-applying an edit is not an edit. */
  unchanged: string[];
  failures: IssueBulkFailure[];
  rekeyed: IssueBulkRekeyed[];
}

export interface IssueMoveRequest {
  statusId: number;
  afterKey?: string | null;
  beforeKey?: string | null;
  /** The column the caller believes the card is in; a card that has left it is a 409. */
  fromStatusId?: number | null;
  /** `true` to move into a full WIP section anyway - a person's call, and a
      key sending it is refused with `403`, whatever the load. */
  wipOverride?: boolean;
}

export interface CommentCreateRequest {
  body: string;
  /** Omitted by everything that just wants to say something. */
  kind?: CommentKind;
  /** Required on an answer, and refused on anything else. */
  answersId?: number;
  /** Offered answers, on a question only. */
  options?: QuestionOption[];
}

// ---- Playbooks ----

/** What the CLI's `--model` takes. Aliases rather than pinned ids, because a
    playbook says "the big one" and should still mean it a year from now. */
export type PlaybookModel = 'haiku' | 'sonnet' | 'opus' | 'fable';

export const PLAYBOOK_MODELS: PlaybookModel[] = ['haiku', 'sonnet', 'opus', 'fable'];

/** The model tiers a pick may name, cheapest first. Mirrors ModelLadder.Picks. */
export const PICK_MODELS: PlaybookModel[] = ['haiku', 'sonnet', 'opus'];

/** What a playbook gets when it is created without one said. Mirrors
    EfHatchPlaybook.DefaultModel, so the form shows what the server would have
    chosen rather than a different guess of its own. */
export const PLAYBOOK_MODEL_DEFAULT: PlaybookModel = 'sonnet';

/** What the CLI's `--effort` takes, cheapest first. */
export type PlaybookEffort = 'low' | 'medium' | 'high' | 'xhigh' | 'max';

export const PLAYBOOK_EFFORTS: PlaybookEffort[] = ['low', 'medium', 'high', 'xhigh', 'max'];

/** Mirrors EfHatchPlaybook.DefaultEffort - see PLAYBOOK_MODEL_DEFAULT. */
export const PLAYBOOK_EFFORT_DEFAULT: PlaybookEffort = 'medium';

/** Whether the issue's children are consulted: not at all, or it must have
    none or at least one. Exclusive, unlike types - a row speaks for one shape. */
export type PlaybookShape = 'any' | 'leaf' | 'parent';

export const PLAYBOOK_SHAPES: PlaybookShape[] = ['any', 'leaf', 'parent'];

/** Mirrors EfHatchPlaybook.DefaultShape - see PLAYBOOK_MODEL_DEFAULT. */
export const PLAYBOOK_SHAPE_DEFAULT: PlaybookShape = 'any';

/** One row of the matrix: a transition, the types and shape it speaks for, and
    what an agent making that move is told and spent on. Mirrors PlaybookDto. */
export interface Playbook {
  id: number;
  fromStatusId: number;
  fromStatusName: string;
  toStatusId: number;
  toStatusName: string;
  /** Empty means every type. */
  types: IssueType[];
  shape: PlaybookShape;
  prompt: string;
  /** What this row was prescribed - mirrors PlaybookDto.DefaultPrompt. `prompt` is
      always the effective text; null means no prescribed text to compare against (an
      operator's own new row, every repo-sourced file row). */
  defaultPrompt: string | null;
  /** An alias, or a pinned id an operator typed by hand. */
  model: string;
  effort: string;
  /** Millions of tokens, or null for no cap. */
  budget: number | null;
  briefLimit: number | null;
  /** Empty means every tool. */
  deniedTools: string[];
  isCheck: boolean;
  /** True for the row a session answers one ambition question on; it edits nothing. */
  answersQuestions: boolean;
  /** True for the row a session works out what a change to an ambition does to its epics in flight on; it edits nothing. */
  worksOutChanges: boolean;
  /** True for the row a session shapes a draft ambition on - its title, Specification and capabilities; it edits nothing in the tree. */
  shapesAmbition: boolean;
  /** True for the row a session designs a ticket on before it is broken down - flows, pictures and a direction in its Specification. */
  designs: boolean;
  /** True for the row a session splits a ticket on - what stays, and what is parked until an answer comes. The board reads neither of its columns. */
  splits: boolean;
  /** Seconds a claim under this row may go without a word, or null to inherit the server's lapse. */
  quietLimitSeconds: number | null;
  /** The server's sentence for a row the dispatcher can never pick; null when reachable. */
  unreachableReason: string | null;
  /** Seconds a session under this row may run before it is cut off, or null for no limit. */
  maxRunSeconds: number | null;
  /** The Ollama id a move under this row runs on when it runs locally, or null for never. */
  localModel: string | null;
  updatedAt: string;
  /** The one project this row speaks for, or null to speak for every project. */
  projectId: number | null;
  projectKey: string | null;
  projectName: string | null;
}

/** One row's proposed edit: its before and after, and which fields differ.
    Mirrors PlaybookProposalChangeDto. */
export interface PlaybookProposalChange {
  id: number;
  playbookId: number | null;
  before: Playbook;
  after: Playbook;
  changedFields: string[];
  outOfDate: boolean;
  outOfDateReason: string | null;
}

/** A batch of row edits proposed together, awaiting an operator's decision.
    Mirrors PlaybookProposalDto. */
export interface PlaybookProposal {
  id: number;
  reason: string;
  issueKey: string | null;
  author: string;
  state: 'pending' | 'approved' | 'rejected';
  createdAt: string;
  decidedAt: string | null;
  decidedBy: string | null;
  changes: PlaybookProposalChange[];
}

/** Mirrors PlaybookProposalApproveResponse. */
export interface PlaybookProposalApproveResult {
  approved: number;
  playbooks: Playbook[];
}

/** Mirrors PlaybookProposalRejectResponse. */
export interface PlaybookProposalRejectResult {
  rejected: number;
}

export interface PlaybookCreateRequest {
  fromStatusId: number;
  toStatusId: number;
  types?: IssueType[];
  prompt: string;
  model?: string;
  effort?: string;
  budget?: string;
  briefLimit?: string;
  quietLimitSeconds?: string;
  maxRunSeconds?: string;
  localModel?: string;
  shape?: PlaybookShape;
  deniedTools?: string[];
  isCheck?: boolean;
  answersQuestions?: boolean;
  worksOutChanges?: boolean;
  shapesAmbition?: boolean;
  designs?: boolean;
  splits?: boolean;
  projectId?: string;
}

/** Null or absent leaves a field alone, as everywhere else in Hatch. */
export interface PlaybookPatchRequest {
  fromStatusId?: number;
  toStatusId?: number;
  types?: IssueType[];
  /** Undefined or null leaves it alone. '' or whitespace hands the override back to
      defaultPrompt - refused where the row has none. A non-empty value sets the
      override; one byte-identical to defaultPrompt is stored as no override - the same
      three states budget carries. */
  prompt?: string;
  model?: string;
  effort?: string;
  budget?: string;
  briefLimit?: string;
  quietLimitSeconds?: string;
  maxRunSeconds?: string;
  localModel?: string;
  shape?: PlaybookShape;
  deniedTools?: string[];
  isCheck?: boolean;
  answersQuestions?: boolean;
  worksOutChanges?: boolean;
  shapesAmbition?: boolean;
  designs?: boolean;
  splits?: boolean;
  projectId?: string;
}

// ---- Work ----

/** What an agent should do next and how, answered in one request. Every part
    of it is decided on the server - which issue, which column it is headed
    for, whether it may go there at all, and which playbook speaks for the move
    - so that this page and `hatch.sh` never disagree. Mirrors WorkDto. */
export interface Work {
  issue: Issue;
  fromStatus: Status;
  /** The column to the right, or null at the end of the board. */
  toStatus: Status | null;
  /** What the session would be told, and what it may spend. Null when no row
      covers the move. */
  playbook: Playbook | null;
  children: IssueCard[];
  /** Both halves: the open ones say why it is not dispatched, the answered
      ones are what a session would be dispatched knowing. */
  questions: Question[];
  /** Why an agent should not be spawned at this issue, or null when one
      should. A sentence, meant to be printed as it is. */
  blocked: string | null;
}

/** One row of a pass: an issue the dispatcher looked at, and what it decided
    about it. The fields `Work` carries, minus the playbook prompt, the
    children and the questions - those three are the payload of a dispatch,
    one agent on one issue, and loading them for every row would make a
    whole-board read expensive for nothing. Mirrors QueueEntryDto. */
export interface QueueEntry {
  issue: Issue;
  fromStatus: Status;
  /** The column to the right, or null at the end of the board. */
  toStatus: Status | null;
  /** Why the pass folded past this issue, or null where it did not. */
  blocked: string | null;
  /** One of `advance` (every ordinary move), `conflicts` or `build` - the
      latter two are a review-column dispatch that starts and ends in the
      same column. As on `Work`. */
  kind: 'advance' | 'conflicts' | 'build';
  /** Carried past a column with no session - an express issue, a child its
      parent pulled, an epic entering the WIP section, or a story or bug
      carried under a running epic. As on `Work`. */
  hop: boolean;
  /** Which of the six reasons carried `hop`. Null when `hop` is false. */
  hopKind: 'express' | 'parent' | 'epic' | 'under' | 'approve' | 'close' | null;
  /** The epic's key that carried this hop, when `hopKind` is `'under'` - null otherwise. */
  hopUnder: string | null;
  /** Why a row that carries no `blocked` is clear at all, where that is not
      otherwise obvious - today, only that a stall question lapsed. Null on
      every row that is clear for the ordinary reason, which is most of
      them. */
  clearNote: string | null;
  /** What a session dispatched for this row would run on - the issue's
      override, else the playbook's. As on `QueueEntryDto`. */
  model: string | null;
  /** The matched playbook's denied-tools rules as written; null where none
      matched, empty where it denies nothing. As on `QueueEntryDto`. */
  deniedTools: string[] | null;
  /** Which of the eight kinds folded this row, or null exactly where
      `blocked` is null. Lets a client group the queue without parsing the
      sentence. As on `QueueEntryDto`. */
  blockedKind: 'working' | 'wip' | 'dependency' | 'turn' | 'family' | 'person' | 'other' | 'usage' | null;
  /** True on a row no pass will clear on its own; its `blocked` sentence starts
      `deadlocked - `. `blockedKind` is unchanged. As on `QueueEntryDto`. */
  deadlocked?: boolean;
  /** The names of the live runners that could take this row's step, sorted;
      null or absent where the server did not judge (the read did not ask, or the
      row is blocked), empty where nobody can. As on `QueueEntryDto`. */
  takers?: string[] | null;
  /** Every live runner that cannot take this row's step and why, filled only
      where `takers` has fewer than two names; null or absent where not judged.
      As on `QueueEntryDto`. */
  untaken?: RunnerReason[] | null;
  /** The level of the project this row's issue sits in: `paused`, `normal` or
      `expedited`. As on `QueueEntryDto`. */
  projectPriority?: ProjectPriority | null;
}

/** A live runner and the one reason it cannot take a step. Mirrors
    `RunnerReasonDto`. */
export interface RunnerReason {
  runner: string;
  reason: string;
}

/** One column's share of a subtree: how many of its leaves sit there. A status
    no leaf is in is absent, not zero - the column list is already held here.
    Mirrors RollupSliceDto. */
export interface RollupSlice {
  statusId: number;
  count: number;
}

/** What a subtree adds up to, computed on the server so this page, the CLI and
    anything holding an API key read the same number. The unit is the leaf - an
    issue with no children - and a childless issue counts as one leaf in its own
    column. Mirrors RollupDto. */
export interface Rollup {
  /** What `slices` sums to. */
  leaves: number;
  /** Leaves in a terminal column: the numerator of "how far along is this". */
  done: number;
  /** Open questions on this issue and everything below it, at any depth.
      Non-zero means it is blocked on a person rather than on an agent. */
  waiting: number;
  /** Board order (`sortOrder`, then id), empty columns absent. */
  slices: RollupSlice[];
}

/** One direct child, with its own rollup. Mirrors ChildRollupDto. */
export interface ChildRollup {
  issue: IssueCard;
  /** No children of its own - draw a status pill rather than a bar. Carried
      rather than inferred from `leaves === 1`, because a story with a single
      task and a task with none are not the same thing. */
  isLeaf: boolean;
  rollup: Rollup;
}

/** One subtree and the row under it: the issue page's Progress card. Mirrors
    IssueRollupDto. */
export interface IssueRollup {
  key: string;
  rollup: Rollup;
  children: ChildRollup[];
}

/** One epic on the Plan page: the card, what everything beneath it adds up to,
    and the epics beneath it drawn the same way. Mirrors PlanEntryDto. */
export interface PlanEntry {
  issue: IssueCard;
  isLeaf: boolean;
  /** The whole subtree, not only the epics in `children` - every story, task
      and bug under it at any depth. */
  rollup: Rollup;
  /** The epics below this one, each appearing exactly here and not again at the
      top level, so the tree is drawn once. Ordered by key. */
  children: PlanEntry[];
}

/** The landscape in one request: every epic and what it adds up to. Mirrors
    PlanDto. */
export interface Plan {
  /** The epics with no parent, each carrying the epics beneath it. Ordered by
      key; whichever order the page wants is the page's to apply. */
  epics: PlanEntry[];
  /** The work hanging under no epic at all - the leaves below every root issue
      that is not an epic, and `leaves: 0` when there is none. It is here so the
      Plan page cannot quietly hide half the tracker from an operator who filed
      a story without a parent. */
  loose: Rollup;
}

// ---- Reports ----

/** One active stretch of an issue in one column, clipped to the range asked
    for. `to` is null while the stretch continues past the range's end. Mirrors
    TimelineSegmentDto. */
export interface TimelineSegment {
  statusId: number;
  from: string;
  to: string | null;
}

/** One row of the timeline: an issue, when it was active in the range, and the
    rows beneath it that were active too. Mirrors TimelineEntryDto. */
export interface TimelineEntry {
  issue: IssueCard;
  /** The issue's creator; an empty string on the Other entry. */
  createdBy: string;
  /** The issue has no children in the tracker at all - the same meaning as
      `PlanEntry.isLeaf` - whether or not any are in `children`. */
  isLeaf: boolean;
  /** The issue's own active stretches in the range, oldest first. May be empty
      on a child that is present only because a descendant has activity, and on
      no top-level epic. */
  segments: TimelineSegment[];
  /** In rank order, only those with activity in the range at or below them. */
  children: TimelineEntry[];
}

/** When the work happened: every top-level epic active in a range, and the
    work beneath each. Mirrors TimelineDto. */
export interface Timeline {
  from: string;
  to: string;
  /** Top-level epics with an active stretch of their own in the range, ordered
      by the start of their first segment, then key. */
  epics: TimelineEntry[];
  /** The work under no epic as one synthetic entry (card key `other`, type
      `epic`, title `Other`, `statusId` 0, empty `projectKey`), whose segments
      are one hull segment. Null when nothing loose was active. */
  other: TimelineEntry | null;
  /** The distinct creators of the top-level rows of the answer before the
      `createdBy` filter, sorted. */
  creators: string[];
  /** Stretches in the range that named a column no longer on the board and
      were left out. */
  unresolved: number;
}

/** One grid step of a cumulative flow: the instant, and how many issues sat in
    each column then, parallel to CumulativeFlow.columns, and in each project,
    parallel to CumulativeFlow.projects. Mirrors CumulativeFlowPointDto. */
export interface CumulativeFlowPoint {
  at: string;
  counts: number[];
  projectCounts: number[];
}

/** How many issues sat in each board column over time, one point per grid
    step. Mirrors CumulativeFlowDto. */
export interface CumulativeFlow {
  from: string;
  to: string;
  /** The grid's bucket size in minutes: the finest rung of 1, 5, 15, 30, 60,
      180, 360, 720, 1440 or 10080 that fits the point budget. */
  stepMinutes: number;
  /** The board's own columns, in board order, deferred columns excluded -
      parallel to each point's `counts`. */
  columns: number[];
  /** The project keys in scope, in `/api/projects`'s own order -
      parallel to each point's `projectCounts`. */
  projects: string[];
  /** One per grid step, oldest first. */
  points: CumulativeFlowPoint[];
  /** Stretches in the range that named a column no longer on the board and
      were left out. */
  unresolved: number;
}

// ---- Rework ----

/** The pull-request half of one window of rework. The last four are null when
    no pull request merged. Mirrors ReworkPullRequestsDto. */
export interface ReworkPullRequests {
  merged: number;
  fixUpSessions: number;
  fixUpCostUsd: number;
  /** Fix-up sessions the agent reported no price for: unpriced, not free. */
  fixUpUnpriced: number;
  builds: number;
  conflicts: number;
  fixUpSessionsPerPullRequest: number | null;
  fixUpCostUsdPerPullRequest: number | null;
  buildsPerPullRequest: number | null;
  conflictsPerPullRequest: number | null;
}

/** An issue and how many of its sessions errored having spent nothing.
    Mirrors ReworkErroredDto. */
export interface ReworkErrored {
  key: string;
  count: number;
}

/** One window of one row of the rework report. `pullRequests` is null for a
    project that lands on the trunk, and for a board with no pull-request
    project: none, not zero. Mirrors ReworkPeriodDto. */
export interface ReworkPeriod {
  ticketsDone: number;
  sessionsOnDone: number;
  /** Null when no ticket is done. */
  sessionsPerTicketDone: number | null;
  erroredNoSpend: number;
  /** Up to three, most first. */
  erroredNoSpendTop: ReworkErrored[];
  pullRequests: ReworkPullRequests | null;
}

/** One project's rework, or the board's. Both are null on the board row.
    Mirrors ReworkRowDto. */
export interface ReworkRow {
  projectId: number | null;
  key: string | null;
  current: ReworkPeriod;
  previous: ReworkPeriod;
}

/** How much work came back over a window and the window before it of the same
    length. Mirrors ReworkDto. */
export interface Rework {
  from: string;
  to: string;
  previousFrom: string;
  previousTo: string;
  /** One per project, in key order. */
  projects: ReworkRow[];
  /** The projects above, summed. */
  board: ReworkRow;
}

/** One step of the WIP report, shared by every slice. Mirrors
    WipReportStepDto. */
export interface WipReportStep {
  start: string;
  end: string;
  /** Runners holding no claim at `end`. */
  idleRunners: number;
}

/** One slice at one step of the WIP report. Mirrors WipReportSliceStepDto. */
export interface WipReportSliceStep {
  load: number;
  parked: number;
  /** The limit as it is today, resolved against the runners at the instant
      where it is a multiple; null where none is set. */
  limit: number | null;
  /** The multiple of runners `limit` is set as; null where it is a fixed
      number or none is set. */
  perRunner: number | null;
  /** How many runners `limit` was resolved against; null where it is not a
      multiple. */
  runners: number | null;
  atLimit: boolean;
}

/** One slice of the WIP report: the issue types it counts, and a figure for
    each step. Mirrors WipReportSliceDto. */
export interface WipReportSlice {
  types: IssueType[];
  steps: WipReportSliceStep[];
}

/** How full each WIP slice was across a window, how much of it was parked,
    and how many runners sat idle. House-wide: no project narrows it. Mirrors
    WipReportDto. */
export interface WipReport {
  from: string;
  to: string;
  /** Sixty, or 1440 past forty-eight hours. */
  stepMinutes: number;
  /** The steps, in time order; each slice's steps line up with these. */
  steps: WipReportStep[];
  /** Every slice, in the order the board prints them. */
  slices: WipReportSlice[];
}

/** One reason's part of a row of the time split: the hours, the share of the
    row's span time, and the median hours a ticket spent on it, null where the
    row has no tickets. Mirrors TimeSplitReasonDto. */
export interface TimeSplitReason {
  /** One of `agent`, `person`, `dependency`, `wip`, `build`, `train` or `runner`. */
  reason: string;
  totalHours: number;
  /** Between zero and one. */
  share: number;
  medianHours: number | null;
}

/** A project's row of the time split, or the board's, whose id and key are
    null. Every row carries all seven reasons, in order. Mirrors
    TimeSplitRowDto. */
export interface TimeSplitRow {
  projectId: number | null;
  key: string | null;
  /** How many finished tickets the row counts. */
  tickets: number;
  reasons: TimeSplitReason[];
}

/** One finished ticket and how its time divided. `seconds` is whole seconds
    for each reason and adds up to the span less the time the ticket was parked.
    Mirrors TimeSplitTicketDto. */
export interface TimeSplitTicket {
  key: string;
  title: string;
  /** When the ticket first entered a section column. */
  spanStart: string;
  /** When the ticket first entered a terminal column. */
  spanEnd: string;
  seconds: Record<string, number>;
}

/** How the time of finished tickets split between an agent working and each
    kind of waiting, per project and for the board. Tickets arrive oldest
    finish first. Mirrors TimeSplitDto. */
export interface TimeSplit {
  from: string;
  to: string;
  projects: TimeSplitRow[];
  board: TimeSplitRow;
  tickets: TimeSplitTicket[];
}

/** Who answered or approved, and how many times. `kind` is `person`, `key`,
    `board` or `unknown`. Mirrors DecisionActorDto. */
export interface DecisionActor {
  name: string;
  kind: 'person' | 'key' | 'board' | 'unknown';
  count: number;
}

/** What stood waiting on a person at `end`. Mirrors DecisionsOwedStepDto. */
export interface DecisionsOwedStep {
  start: string;
  end: string;
  questions: number;
  pullRequests: number;
  /** Seconds the longest of them had waited at `end`; null when none waited. */
  oldestWaitSeconds: number | null;
}

/** The window-wide half of one row. Mirrors DecisionsOwedWindowDto. */
export interface DecisionsOwedWindow {
  asked: number;
  answered: number;
  lapsed: number;
  /** Questions the board settled in the window. */
  settled: number;
  /** Of the settled, the ones a person has overturned, at any time up to the read. */
  overturned: number;
  /** Null when no question was answered: a wait with nothing behind it. */
  medianWaitSeconds: number | null;
  p90WaitSeconds: number | null;
  answeredBy: DecisionActor[];
  approved: number;
  approvedBy: DecisionActor[];
  /** The questions asked in the window, counted by reason: the five in order,
      then none given. The six add up to `asked`. */
  reasons: DecisionReasonCount[];
}

/** One project's decisions owed, or the board's. `projectId`, `key` and `limit`
    are null on the board row. Mirrors DecisionsOwedRowDto. */
export interface DecisionsOwedRow {
  projectId: number | null;
  key: string | null;
  /** The project's limit as it is today, no history kept. */
  limit: number | null;
  steps: DecisionsOwedStep[];
  window: DecisionsOwedWindow;
}

/** How many decisions a person owed across a window, and who answered them.
    Mirrors DecisionsOwedDto. */
export interface DecisionsOwed {
  from: string;
  to: string;
  /** Sixty, or 1440 past forty-eight hours. */
  stepMinutes: number;
  /** One per project, in key order. */
  projects: DecisionsOwedRow[];
  /** The projects above, summed. */
  board: DecisionsOwedRow;
}

// ---- Board health ----

/** Four counts of the in-flight issues with no children at one bar's end. They
    add up to those issues, not to the bar's `inFlight`, which also counts parents.
    An earlier bar is judged against today's column normals. Mirrors BoardHealthAgesDto. */
export interface BoardHealthAges {
  /** In the column for less than half its normal. */
  healthy: number;
  /** From half the normal up to, and including, the normal. */
  aging: number;
  /** Longer than the normal. */
  pastNormal: number;
  /** The column has no normal yet. */
  noNormal: number;
}

/** The four groups an issue in flight can be in: the strings of `ColumnNormals`. */
export type BoardHealthBand = 'healthy' | 'aging' | 'pastNormal' | 'noNormal';

/** One issue in flight now, as the board health read lists it. Mirrors BoardHealthIssueDto. */
export interface BoardHealthIssue {
  key: string;
  title: string;
  statusId: number;
  statusName: string;
  /** When it entered the column, no earlier than the issue's creation. */
  enteredAt: string;
  /** How long it has stood there, in whole seconds. */
  seconds: number;
  /** The column's normal in seconds; null when the column has none yet. */
  normalSeconds: number | null;
  band: BoardHealthBand;
}

/** One equal slice of a board health window: counts and durations. Mirrors BoardHealthBarDto. */
export interface BoardHealthBar {
  start: string;
  end: string;
  /** Moves right made by the board itself, a runner, or a person: the three
      add up to `moved`. */
  board: number;
  runner: number;
  person: number;
  moved: number;
  /** Where work stood at the bar's end. */
  waiting: number;
  inFlight: number;
  done: number;
  waitingPullRequests: number;
  waitingQuestions: number;
  /** Null when nothing was in flight, or nothing waited. */
  oldestInFlightSeconds: number | null;
  oldestWaitSeconds: number | null;
  /** The in-flight issues with no children, by age against their column's normal. */
  ages: BoardHealthAges;
}

/** The whole health of the board over a window in one read. `bars` is empty
    when no issue is in scope yet. Mirrors BoardHealthDto. */
export interface BoardHealth {
  from: string;
  to: string;
  barMinutes: number;
  bars: BoardHealthBar[];
  total: number;
  previousTotal: number;
  pastNormal: number;
  hasWorkColumn: boolean;
  runners: BoardHealthRunners;
  /** Every issue with no children in flight now, longest stay first. The server
      caps nothing: a page that draws fewer says how many it left out. */
  inFlightIssues: BoardHealthIssue[];
  /** When the latest wait on a person ended; null while anything waits now. */
  lastWaitedAt: string | null;
  /** True when nothing waited in 30 days and lastWaitedAt is a floor, not an event. */
  lastWaitedIsFloor: boolean;
}

/** The states a runner lane's cell can draw, in the order a cell picks among
    them. Mirrors RunnerLanes' own constants. */
export type BoardHealthCellState = 'let-go' | 'down' | 'moved' | 'working' | 'idle' | 'paused' | 'off' | 'blank';

/** What a runner was doing in one bar. Mirrors BoardHealthCellDto. */
export interface BoardHealthCell {
  state: BoardHealthCellState;
  why: string | null;
  /** When an out-of-usage cell's account was due back, an ISO instant; null
      elsewhere, and where the record has none. */
  until: string | null;
}

/** One runner's lane over the window: who it is, how it stands now, and a
    cell for each of the read's bars. Mirrors BoardHealthLaneDto. */
export interface BoardHealthLane {
  name: string;
  up: boolean;
  paused: boolean;
  lastSeenAt: string;
  cells: BoardHealthCell[];
}

/** The runners' half of the board health read. Mirrors BoardHealthRunnersDto. */
export interface BoardHealthRunners {
  up: number;
  paused: number;
  withLane: number;
  lanes: BoardHealthLane[];
}

// ---- Changelog report ----

/** Closed epics bucketed over a window, with the work beneath them. Mirrors
    ChangelogReportDto. */
export interface ChangelogReport {
  from: string;
  to: string;
  bucket: string;
  /** The depth the report groups at. */
  level: 'epic' | 'story';
  /** Whether work under no epic rides alongside the buckets - echoes the request. */
  loose: boolean;
  /** Newest first. */
  buckets: ChangelogReportBucket[];
}

/** One bucket: the window it covers (`end` exclusive), the epics closed inside
    it, and the loose work beside them. Mirrors ChangelogReportBucketDto. */
export interface ChangelogReportBucket {
  start: string;
  end: string;
  groups: ChangelogReportGroup[];
  /** Closed bugs and parentless stories here when `loose` is set; [] otherwise,
      and always [] at `level=story`. */
  loose: ChangelogReportEntry[];
}

/** One closed epic as a bucket draws it. Mirrors ChangelogReportGroupDto. */
export interface ChangelogReportGroup {
  epic: IssueCard;
  /** False when the group exists for a story closing under the epic rather
      than the epic's own close; always true at `level=epic`. */
  closedHere: boolean;
  /** Every issue below the epic, at any depth. */
  descendantCount: number;
  stories: ChangelogReportEntry[];
}

/** One closed issue, as a group's `stories` or a bucket's `loose` draws it.
    Mirrors ChangelogReportEntryDto. */
export interface ChangelogReportEntry {
  key: string;
  title: string;
  type: IssueType;
  projectKey: string;
  releaseNote: string | null;
  closedAt: string;
  priority: IssueCard['priority'];
}

// ---- The battery ----

/** One limit window as the server describes it. Mirrors UtilizationLimit. */
export interface UtilizationLimit {
  /** `session` | `weekly` | `weeklyModel` | `extra`. A string rather than a
      union of four, because a runner may send a window Hatch has never named
      and that row still renders rather than becoming a type error at the
      moment it most needs to be a row. */
  window: string;
  /** What the row is called on screen, decided on the server: `Session`,
      `Weekly`, `Weekly (model)`, or `Extra usage`. No model name is written
      down in Hatch. */
  label: string;
  percent: number;
  /** Null on a window with nothing to run down to - the scoped weekly row
      arrives that way, and the `extra` row always does. Drawn as unknown, not
      as full and not as empty. */
  resetsAt: string | null;
}

/** One runner behind the headline, mine. Mirrors UtilizationRunner. */
export interface UtilizationRunner {
  /** The runner's own name, as the Runners page shows it. */
  name: string;
  /** Whether this runner is up right now, on the same terms the Runners page judges it by. */
  live: boolean;
  /** This runner's own `state`/`readAt`/`receivedAt`/`limits`/`source`/`probeOff`,
      or all six null together where it has never reported a reading of its
      own - up, or just linked, but silent so far. Judged on the same
      five-minute rule as the headline's own `state`. `source` and `probeOff`
      are also null where the runner has said nothing about them. */
  state: string | null;
  readAt: string | null;
  receivedAt: string | null;
  limits: UtilizationLimit[] | null;
  /** Where the runner says its reading came from. */
  source: string | null;
  /** Why the runner's usage probe is off; null when it is not, or unsaid. */
  probeOff: string | null;
}

/** A reading of my own Claude headroom. Mirrors UtilizationReading. */
export interface Utilization {
  /** `ok` read within the freshness window; `stale` outside it - still the
      last thing this account is known to have reported, whose age
      `receivedAt` gives. There is no third state: a reading is kept, not
      swept, and the endpoint answers no content at all rather than a value
      where no runner of mine has ever reported one. */
  state: string;
  /** The runner's own word for when it read the account - its clock, which
      can run ahead or behind Hatch's own. Freshness is judged on
      `receivedAt`, not this. */
  readAt: string;
  /** Hatch's own clock at the moment this reading last actually changed.
      What `state` and a battery's age are judged on. */
  receivedAt: string;
  /** In the order the runner reported them. Nothing here sorts or filters. */
  limits: UtilizationLimit[];
  /** The panel behind the headline: one entry per runner of mine that is
      live, plus whichever one holds the headline reading even once it is no
      longer live. In the order `Runner.JoinAsync` answers in - last seen
      descending, then name - the same order the Runners page reads in. */
  runners: UtilizationRunner[];
}

// ---- What is waiting on a person ----

/** An issue up for review with somewhere to review it, and not held back by a
    conflict or a failed build. Mirrors ReviewDto. */
export interface Review {
  key: string;
  title: string;
  type: string;
  /** Never null, unlike `Issue.pullRequestUrl`: an issue with nowhere to review
      it is not a row here at all, it is a number in
      `inReviewWithoutPullRequest`. Nor is one held back by a conflict or a
      failed build - see `Attention.reviewsHeldBack`. */
  pullRequestUrl: string;
  /** `'success' | 'failure' | 'unknown'` - one of `ReviewBuildStates`. Whether
      every repository's build on the branch's current tip passed. A row held
      back into `Attention.failingBuilds` never reaches this list, so
      `'failure'` is never actually seen here, only drawn and tested. */
  buildState: string;
  /** Whether the branch already holds the trunk's tip, from the counted
      repositories' clean merge checks - null when none has said. Non-null only
      alongside `trunk`. */
  holdsTrunk: boolean | null;
  /** The trunk's name as a runner reported it, or null when `holdsTrunk` is. */
  trunk: string | null;
  /** The path of the project's playbook file a counted clean merge check
      names its pull request as changing, or null when none has. */
  playbookFilePath: string | null;
  /** The path of the project's dependency file (.hatch/dependencies.json) a
      counted clean merge check names its pull request as changing, or null
      when none has. */
  dependencyFilePath: string | null;
}

/** An issue in review whose branch has stopped merging. Mirrors ConflictDto. */
export interface Conflict {
  key: string;
  title: string;
  type: string;
  /** Null when the issue has a branch and no pull request recorded. */
  pullRequestUrl: string | null;
  checks: MergeCheck[];
}

/** An issue in review whose build has failed. Mirrors FailingBuildDto. */
export interface FailingBuild {
  key: string;
  title: string;
  type: string;
  /** Null when the issue has a branch and no pull request recorded. */
  pullRequestUrl: string | null;
  checks: BuildCheck[];
}

/** The merge column's issues that are stuck - conflicted, ambiguous,
    branchless, build-broken, or closed without merging - with the judge's own
    sentence saying why. Mirrors ApprovedHeldDto. */
export interface ApprovedHeld {
  key: string;
  title: string;
  type: string;
  pullRequestUrl: string | null;
  sentence: string;
}

/** An issue whose work reached the trunk but which has not been finished,
    with the judge's own sentence saying why. Mirrors LandingHeldDto. */
export interface LandingHeld {
  key: string;
  title: string;
  type: string;
  sentence: string;
}

/** An issue in review that declared it was finished with no code and is not
    pre-approved, so a person closes it. Mirrors NoCodeHeldDto. */
export interface NoCodeHeld {
  key: string;
  title: string;
  type: string;
  reason: string;
}

/** An issue in review whose branch is a contribution's, in a project that has
    not asked runners to work those: it conflicts with the trunk or its build
    failed, and a person acts on it. Mirrors ContributionHeldDto. */
export interface ContributionHeld {
  key: string;
  title: string;
  type: string;
  pullRequestUrl: string;
  /** What is wrong with the branch, in the judge's words. */
  sentence: string;
  /** The instance the contribution was mirrored from, or null where it was filed here. */
  originInstance: string | null;
  /** The issue's key on originInstance, or null where it was filed here. */
  originKey: string | null;
}

/** An issue the board has deadlocked, with the judge's own sentence saying
    why. Mirrors DeadlockedDto. */
export interface Deadlocked {
  key: string;
  title: string;
  type: string;
  sentence: string;
}

/** An issue whose next move no live runner can take, with the sentence naming
    what is missing - a model or a tool. Mirrors WaitingOnARunnerDto. */
export interface WaitingOnARunner {
  key: string;
  title: string;
  type: string;
  move: string;
  missing: string;
}

/** An issue the loop would carry if every level and pull it inherits were
    honoured, and does not, because the level or pull comes from another
    project. The sentence says whose approval it needs, and names no key where
    the reader cannot see the ancestor. Mirrors ProjectLineHeldDto. */
export interface ProjectLineHeld {
  key: string;
  title: string;
  type: string;
  projectKey: string;
  sentence: string;
}

/** An open issue a person does themselves: its human-work level is human,
    set on it or inherited from an ancestor. `from` names the ancestor it is
    inherited from, and is null when the issue carries the level itself.
    Mirrors HumanWorkRowDto. */
export interface HumanWorkRow { key: string; title: string; type: string; from: string | null }

/** One project whose clear implementation steps no live runner, or only one, can take, with the reasons the rest cannot. Mirrors RunnerCapacityDto. */
export interface RunnerCapacity { projectKey: string; steps: number; keys: string[]; takers: string[]; reasons: RunnerReason[] }

/** A project whose merge train has passed over every runner able to drive it,
    with the head issue it stalled on, the runner elected in its place when the
    newest pass-over was written (null when none was eligible), and the head's
    newest comment as the reason (null when it has none). Mirrors TrainStalledDto. */
export interface TrainStalled {
  projectKey: string;
  projectName: string;
  passedOverRunner: string;
  electedRunner: string | null;
  headKey: string;
  at: string;
  reason: string | null;
}

/** A project whose merge train a runner that was not its elected driver has
    been acting on for longer than the runner-gone bound. `act` is one of the
    train act kinds (`merged`, `brought-current`, `pushed-back`,
    `opened-pull-request`, `landed`); `issueKey` is null when that issue is
    gone; `electedRunner` is null when no runner is elected now; `since` is
    when the run of unelected acts began. Mirrors UnelectedDriverDto. */
export interface UnelectedDriver {
  projectKey: string;
  projectName: string;
  runner: string;
  electedRunner: string | null;
  act: string;
  issueKey: string | null;
  at: string;
  since: string;
}

/** One open goose finding: a condition a check watched stand longer than its
    own bound. Mirrors AttentionFindingDto. */
export interface AttentionFinding {
  id: number;
  check: string;
  /** The project the finding names, or null where the check names none. */
  projectKey: string | null;
  sentence: string;
  /** When the condition began - the age a row shows counts from here. */
  beganAt: string;
  openedAt: string;
  /** The bug filed from this finding, or null until one is. */
  bugIssueKey: string | null;
  /** The issue the finding is about, or null when it is about the project. */
  issueKey: string | null;
}

/** One row of the goose's record: a run of sweeps that reached the same
    conclusions. Mirrors GooseRunDto. */
export interface GooseRun {
  id: number;
  firstRanAt: string;
  lastRanAt: string;
  /** How many sweeps the run holds. */
  sweeps: number;
  /** The longest any of them took, in milliseconds. */
  longestMs: number;
  /** How many checks the run's entries hold. Absent from a server that predates it. */
  checks?: number;
  /** How many of those threw. */
  checksFailed?: number;
}

/** What one check did in a sweep. `error` is what a failed check said. Mirrors GooseEntryDto. */
export interface GooseEntry {
  check: string;
  looked: string;
  concluded: string;
  failed: boolean;
  error: string | null;
}

/** One run with what each check did, in the order they ran. The entries are
    the latest sweep's. Mirrors GooseRunDetailDto. */
export interface GooseRunDetail extends GooseRun {
  entries: GooseEntry[];
}

/** One label and value a check reported about a finding. Mirrors GooseFindingEvidenceDto. */
export interface GooseFindingEvidence {
  label: string;
  value: string;
}

/** One finding the goose opened, open or closed. Mirrors GooseFindingDto. */
export interface GooseFinding {
  id: number;
  check: string;
  subject: string;
  projectKey: string | null;
  sentence: string;
  evidence: GooseFindingEvidence[];
  /** When the condition began - never changes once the finding opens. */
  beganAt: string;
  openedAt: string;
  /** Null while the finding is open. */
  closedAt: string | null;
  /** The bug filed from this finding, or null until one is. */
  bugIssueKey: string | null;
}

/** One thing the board did by itself: a pause it set on a runner, or a question
    it asked about a ticket. Fields foreign to the kind are null. Mirrors GooseActionDto. */
export interface GooseAction {
  /** `pause` or `question`. */
  kind: string;
  /** When the pause began, or the question was asked. */
  at: string;
  /** `standing` or `ended` for a pause; `open`, `answered` or `settled` (the board settled it, nobody answered) for a question. */
  state: string;
  /** The pause's reason, or the question's first line. */
  line: string;
  runner: string | null;
  where: string | null;
  endedAt: string | null;
  issueKey: string | null;
  issueTitle: string | null;
  runners: string[] | null;
  answer: string | null;
  answeredBy: string | null;
}

/** What the board judges of its part: on, or stopped, and why. Mirrors PartStateDto. */
export interface PartState {
  on: boolean;
  stopped: boolean;
  /** A sentence saying why it has stopped, or null. */
  why: string | null;
  lastLookAt: string | null;
  lastPassAt: string | null;
}

/** One reason a pass was made. Mirrors PartWakeDto. */
export interface PartWake {
  /** `change`, `time` or `person`. */
  kind: string;
  sentence: string;
}

/** One pass, without its texts. Mirrors PartPassRowDto. */
export interface PartPassRow {
  id: number;
  createdAt: string;
  wokeBy: PartWake[];
  /** `glance`, or `look` once the glance asked for a closer one. */
  stage: string;
  takenAt: string | null;
  endedAt: string | null;
  /** `done`, `refused`, `failed` or `lost`; null while it is open. */
  outcome: string | null;
  why: string | null;
  glanceModel: string | null;
  glanceTokens: number;
  glanceCost: number;
  lookModel: string | null;
  lookTokens: number;
  lookCost: number;
}

/** One pass with everything it holds, its texts as stored. Mirrors PartPassDetailDto. */
export interface PartPassDetail {
  pass: PartPassRow;
  head: string;
  glanceText: string;
  glanceAnswer: string | null;
  lookText: string | null;
  lookAnswer: string | null;
  /** JSON: the open threads the pass was given. May be empty or malformed. */
  notebookBefore: string;
  notebookAfter: string | null;
  /** JSON: `[{ text, ticket? }]`. */
  say: string | null;
  /** JSON: `[{ kind, ticket, reason }]`. */
  proposals: string | null;
  /** JSON: `[KEY]`. */
  read: string | null;
  seen: string[];
  seenEventId: number;
}

/** The board's part and how it is set. Mirrors PartDto. */
export interface Part {
  name: string;
  runner: string | null;
  glanceModel: string | null;
  lookModel: string | null;
  gapMinutes: number;
  passesPerDay: number;
  askedAt: string | null;
  askedBy: string | null;
  lastPass: PartPassRow | null;
  openPass: PartPassRow | null;
  lastLookAt: string | null;
  state: PartState | null;
  /** Null while the part is off. */
  runnerTakes?: PartRunner | null;
}

/** What came of one kind of action in the last 30 days. Mirrors PartActionCountsDto. */
export interface PartActionCounts {
  pressed: number;
  refused: number;
  ranOut: number;
  doneAlone: number;
  undone: number;
}

/** The four levels, least to most: `say`, `propose`, `do-and-report`, `do`. */
export type PartLevel = 'say' | 'propose' | 'do-and-report' | 'do';

/** One kind of action the part may propose, and how far it may go alone. Mirrors PartActionDto. */
export interface PartAction {
  kind: string;
  /** What the button says. */
  words: string;
  /** Whether a person can put it back in one press. */
  undoable: boolean;
  level: PartLevel;
  setBy: string | null;
  setAt: string | null;
  last30Days: PartActionCounts;
}

/** One thing the part proposed that a person could do. Mirrors PartProposalDto. */
export interface PartProposal {
  id: number;
  kind: string;
  words: string;
  /** The ticket's key, or `null` for a proposal about a project, a runner or a finding: the sentence says what it is about. */
  ticket: string | null;
  title: string;
  sentence: string;
  reason: string;
  forPerson: string | null;
  /** `open`, `pressed`, `declined`, `expired`, `stale`, `done-alone` or `undone`. */
  state: string;
  createdAt: string;
  expiresAt: string | null;
  endedAt: string | null;
  endedBy: string | null;
  endedWhy: string | null;
}

/** How a proposal stands after a press or an undo. A `403` or `409` carries it as the error's body. Mirrors PartProposalPressDto. */
export interface PartProposalPress {
  done: boolean;
  why: string | null;
  proposal: PartProposal;
}

/** One thing the part is watching. Mirrors PartThreadDto. */
export interface PartThread {
  id: number;
  ticket: string | null;
  thing: string | null;
  watching: string;
  expects: string;
  lookAt: string;
  correctedBy: string | null;
  correctedAt: string | null;
  closedAt: string | null;
}

/** A person's correction to a thread. A field left out is left as it is. Mirrors PartThreadPatchRequest. */
export interface PartThreadPatchRequest {
  watching?: string;
  expects?: string;
  /** An ISO instant, after now and within the server's limit. */
  lookAt?: string;
}

/** The part's settings, replaced whole. Mirrors PartWriteRequest; null names no runner or model, or the default. */
export interface PartWriteRequest {
  runner: string | null;
  glanceModel: string | null;
  lookModel: string | null;
  gapMinutes: number | null;
  passesPerDay: number | null;
}

/** A run of looks that made no pass. Mirrors PartLookDto. */
export interface PartLook {
  id: number;
  firstAt: string;
  lastAt: string;
  looks: number;
}

/** One thing that waits on a person. Mirrors WaitingItemDto. */
export interface WaitingItem {
  kind: string;
  key: string | null;
  projectKey: string | null;
  title: string;
  do: string;
  why: string;
  since: string;
  minutes: number;
  holds: number;
  frees: number;
  clearedBy: string;
  also: { kind: string; why: string }[];
  /** The goose finding a goose-finding item is, which has no ticket to name it; null for every other item. */
  findingId: number | null;
  /** Where the item is several tickets done in one sitting, each of them; `key` is the first. */
  tickets?: WaitingTicket[] | null;
}

/** One ticket of a grouped waiting item. Mirrors WaitingTicketDto. */
export interface WaitingTicket {
  key: string;
  title: string;
  do: string;
  minutes: number;
  /** When it began to wait; absent from a server that predates it. */
  since?: string | null;
}

/** One week of the hours work waited on a person. Mirrors WaitWeekDto. */
export interface WaitWeek {
  /** The Monday 00:00 UTC the week began on. */
  from: string;
  /** The next Monday 00:00 UTC, not part of the week. */
  to: string;
  /** False for the week that is not over, whose figures are so far. */
  finished: boolean;
  personHours: number;
  /** How many tickets finished in the week. */
  tickets: number;
  /** How many of them waited on a person at all. */
  waited: number;
  /** Between zero and one. */
  share: number;
  /** Whether the board's part made its first pass in this week. */
  firstPass: boolean;
}

/** The last twelve weeks, oldest first, the current one last. Mirrors WaitWeeksDto. */
export interface WaitWeeks {
  weeks: WaitWeek[];
}

/** The goose's own state. Mirrors AttentionGooseDto. */
export interface AttentionGoose {
  /** When the newest run's last sweep ran, or null when no run is stored. */
  lastSweepAt: string | null;
  intervalSeconds: number;
  /** True when the last sweep is older than three intervals, judged by the server's own clock. */
  stopped: boolean;
}

/** The merge column's issues the loop is still progressing on its own - about
    to merge, about to update, or waiting on its own next poll. Mirrors
    ApprovedWaitingDto. */
export interface ApprovedWaiting {
  key: string;
  title: string;
  type: string;
  pullRequestUrl: string | null;
  kind: string;
  sentence: string;
}

/** Who a stalled issue waits on: a person for a held row or one the board has
    given up resuming, `loop` when the board still resumes it by itself.
    Mirrors StalledKinds. */
export type StalledKind = 'person' | 'loop';

/** One non-terminal, non-deferred issue that is held or marked stalled.
    Mirrors StalledIssueDto (Hatch.Contracts). */
export interface StalledIssue {
  key: string;
  title: string;
  type: string;
  /** When the board marked it stalled; null when it is only held. */
  stalledAt: string | null;
  /** The reason the stall gave, when it gave one. */
  stalledWhy: string | null;
  /** Whether a person has held it. */
  held: boolean;
  /** How many times in a row the loop let it go; 0 when it is not marked stalled. */
  letGo: number;
  /** The queue's own words for the fold; null when nothing folds it now. */
  sentence: string | null;
  kind: StalledKind;
}

/** The two things that stop a night, read at one instant. Mirrors AttentionDto.

    One shape rather than two reads because the control's loudness is a single
    number, and a badge counted at one instant beside a panel drawn from another
    shows up as a lit widget whose list is empty. */
export interface Attention {
  /** The review column's issues that carry a pull request, in that column's own
      board order, and are not held back by a conflict or a failed build - see
      `reviewsHeldBack`. Which column that is, is the server's to say - measured
      off the board's shape, and deliberately not re-derived here from `/board`. */
  reviews: Review[];
  /** How many stand in that column with nothing to review them. Said in the
      empty state and never counted towards the badge - see `attentionCount`. */
  inReviewWithoutPullRequest: number;
  /** Every open question in the house, oldest first - the same list, order and
      definition of open the rest of Hatch uses. */
  questions: Question[];
  /** The review column's issues whose branch conflicts with the trunk, in that
      column's board order, each with only the repositories that conflict. The
      loop's to fix, so never counted towards the badge - see `attentionCount`. */
  conflicts: Conflict[];
  /** The review column's issues whose build on the branch's tip failed, in that
      column's board order, each with only the repositories that failed. The
      loop's to fix, so never counted towards the badge - see `attentionCount`.
      Absent from a board that predates them. */
  failingBuilds?: FailingBuild[];
  /** How many issues in that column carry a pull request but are held back -
      listed under `conflicts` or `failingBuilds` in this same response, so a
      pull request never appears in both halves. Held back because a red build
      or a conflict is not ready for a person, and the loop is already on it. */
  reviewsHeldBack: number;
  /** Every repository's trunk whose latest build failed, or is still running
      with a check that has already failed - a person's to fix, unlike
      `failingBuilds`, because no agent owns a trunk. Ordered by canonical,
      then trunk. Absent from a board that predates it. */
  trunkBuilds?: TrunkBuild[];
  /** Every runner still being heard from that is out of usage, soonest
      reset first. Not counted towards the badge - it lights a dot instead, see
      `attentionCount`'s remarks. Absent from a board that predates it. */
  exhaustedRunners?: ExhaustedRunner[];
  /** One entry per current failure of a runner this reader is sent - their own
      runners', and an admin's also those that belong to nobody - longest-standing
      first. Counted towards the badge, one each: unlike out of usage, a failing
      runner is a thing a person fixes. Absent from a board that predates it. */
  runnerFailures?: AttentionRunnerFailure[];
  /** The merge column's issues that are stuck, with the judge's own sentence
      saying why - a person's to fix, every time. Absent from a board that
      predates them. */
  approvedHeld?: ApprovedHeld[];
  /** The issues whose work landed on the trunk but stopped short of done, with
      the judge's own sentence saying why - a person's to fix, every time.
      Absent from a board that predates them. */
  landingHeld?: LandingHeld[];
  noCodeHeld?: NoCodeHeld[];
  /** The review-column contributions runners will not work, with the sentence
      saying what is wrong with each branch - a person's to act on. Absent from
      a board that predates them. */
  contributionsHeld?: ContributionHeld[];
  /** The issues the board has deadlocked, with the judge's own sentence saying
      why - a person's to fix, every time. Absent from a board that predates it. */
  deadlocked?: Deadlocked[];
  /** The backup folder gone wrong - failing, or stale - with the judge's own
      sentence saying why, and when the last good copy was taken: a person's to
      fix, every time. Null when backups are healthy or not configured. Absent
      from a board that predates it. */
  backup?: BackupAttention | null;
  /** The issues whose next move no live runner can take, and what each lacks:
      a person's to fix, every time. Lights the control and draws no pill.
      Absent from a board that predates it. */
  waitingOnARunner?: WaitingOnARunner[];
  /** The issues held at a project line: a level or pull from another project
      that the loop does not honour, so a person there sets the level on the
      issue or moves it. Lights the control and draws no pill. Absent from a
      board that predates it. */
  heldAtProjectLine?: ProjectLineHeld[];
  /** The open issues a person does themselves, and where each level is
      inherited from. Lights the control and draws no pill. Absent from a
      board that predates it. */
  humanWork?: HumanWorkRow[];
  /** The projects whose clear implementation steps no live runner, or only
      one, can take, and why the rest cannot: a person's to fix, every time.
      Absent from a board that predates it. */
  runnerCapacity?: RunnerCapacity[];
  /** The projects whose merge train passed a driver over and has not heard
      from it since. Listed, not counted: the row stays until that runner next
      checks in, and one that died never does. Absent from a board that
      predates it. */
  trainStalled?: TrainStalled[];
  /** The key of every project whose merge train stands, by key, for the
      projects this reader may see: the train button wears its pip while the
      list is not empty. Counted nowhere. Absent from a board that predates it. */
  standingTrains?: string[];
  /** The projects whose merge train a runner that was not its elected driver
      has been acting on for longer than the runner-gone bound, newest act
      under two hours old. Counted, like the backup row, and adds no pill.
      Absent from a board that predates it. */
  unelectedDrivers?: UnelectedDriver[];
  /** The merge column's issues the loop is still progressing on its own.
      Absent from a board that predates them. */
  approvedWaiting?: ApprovedWaiting[];
  /** Every non-terminal, non-deferred issue that is held or marked stalled, in
      board order - column, then rank, then id - each with who it waits on:
      `person` when only a person can move it on, `loop` when the board
      resumes it by itself. Absent from a board that predates it. */
  stalled?: StalledIssue[];
  /** The board's resume window in seconds, 0 when the board does not resume a
      stalled issue on its own. Absent from a board that predates it. */
  stallResumeSeconds?: number;
  /** Every open goose finding the reader may see, longest-standing first. Absent
      from a board that predates it. */
  findings?: AttentionFinding[];
  /** How many questions are on the Ballot only because a session split a ticket
      nobody has seen, or a day to look again that has come. Not among
      `questions`: only the Ballot's own row counts them. Absent from a board
      that predates it. */
  parkedOnBallot?: number;
  /** The goose's own state: when it last swept, and whether it has stopped.
      Absent from a board that predates it. */
  goose?: AttentionGoose;
  /** The board's part, for an admin whose scope is not narrowed. Absent for
      everybody else and from a board that predates it. */
  part?: PartState | null;
}

/** One runner out of usage, for the top of the attention panel. */
export interface ExhaustedRunner {
  /** What it calls itself - the same string the Runners page keys on. */
  name: string;
  /** The machine and checkout it runs from, `host:/path`, or null when it never said. */
  where: string | null;
  /** When it expects to reset. */
  exhaustedUntil: string;
}

/** One thing a runner cannot do now, for the attention panel. Mirrors AttentionRunnerFailureDto. */
export interface AttentionRunnerFailure {
  /** What the runner calls itself - the same string the Runners page keys on. */
  name: string;
  /** The checkout it is at, `host:/path`, or null where none was named. */
  where: string | null;
  /** `forge`, `signing`, `agent-signed-out`, `agent-not-starting`, `board-paused` or `install`. */
  kind: string;
  /** What the tool said, one line, or null where it said nothing. */
  why: string | null;
  /** When a beat first found it failing. */
  beganAt: string;
}

// ---- Who is sitting here ----

/** Who is at the browser. Mirrors MeDto.

    Answered in both modes; 204 (read as null) only for a key, which is
    nobody the bar should draw. */
export interface Me {
  /** `local` when the wall is off, `person` when a grant holds a person, `none`
      when the wall is off and nobody local answered either - a browser that has
      not signed in. `key` mirrors MeDto's other Kind value, but a browser
      never actually receives it - only a Bearer key reaches that branch, and
      a browser's fetch sends none. */
  kind: 'local' | 'person' | 'none' | 'key';
  /** What events written from this browser will say. Empty for `none`. */
  name: string;
  /** Null for `local`, which has no role to gate on. */
  role: 'user' | 'admin' | null;
  /** Whether anybody actually said so, or whether this is the built-in
      default. False is what makes the gear's own panel explain what to set -
      the one thing a first run needs told and the one thing correct
      behaviour cannot say. */
  configured: boolean;
  /** Whether there is a grant to end. */
  canSignOut: boolean;
  /** Whether an authority is configured to sign in with. False once a grant already holds someone. */
  canSignIn: boolean;
  /** Which projects the caller reaches - a key reads its owner's. Absent from a
      server that predates it, which reads as "carry on as before". Mirrors MeScopeDto. */
  scope?: MeScope;
  /** The caller's chosen home screen - a key reads its owner's. Absent from a
      server that predates it, which reads as `board`. Mirrors MeDto.Home. */
  home?: 'board' | 'ambitions' | 'readiness';
  /** When the caller is away until, an ISO time, or null when they are not away or the time has passed. Mirrors MeDto.AwayUntil. */
  awayUntil?: string | null;
}

/** Whether Peck, the app at `/peck/`, is on. Mirrors what `GET /api/peck` answers. */
export interface PeckState {
  enabled: boolean;
}

/** What `GET /api/me/work-sessions/running` answers: the person's running work session, or none. The board
    reads only the start, to draw the clocked-in mark. */
export interface RunningWorkSession {
  session: { startedAt: string; endedAt: string | null } | null;
}

/** `none` is a scope with no project in it; `all` does not list the projects
    (`/api/projects` does), and `some` lists their ids, ascending. */
export interface MeScope {
  mode: 'all' | 'some' | 'none';
  projectIds: number[];
}

// ---- Settings ----

/** The settings a Hatch install of its own has. Mirrors HatchSettingsDto. */
export interface HatchSettings {
  /** Dots when a token is set, empty when none is - never the token itself. */
  claudeSubscriptionToken: string;
  /** Dots when a Codex API key is set, empty when none is - never the key itself. */
  codexApiKey: string;
  /** Dots when a Grok Build (xAI) API key is set, empty when none is - never the key itself. */
  xaiApiKey: string;
  /** Whether there is a name here to set at all: false wherever the wall is up,
      because there the name comes from the grant and the field would be a lie. */
  localPersonNameApplies: boolean;
  /** The name as stored, or empty. Not a secret, so it comes back to be edited. */
  localPersonName: string;
  /** The site-wide cap on tokens a runner with none of its own runs under. Null for no cap. */
  defaultMaxTokens: number | null;
  /** The site-wide cap on tokens per hour a runner with none of its own runs under. Null for no cap. */
  defaultMaxTokensPerHour: number | null;
  /** Whether a secret can be saved: true when `HATCH_SECRET_KEY` is set. When false a save carrying one is refused; removing one still works. */
  canSaveSecrets: boolean;
  /** Which of the three secrets is set, unset, or stored but unreadable. The dotted fields above keep their meaning: dots when set and readable, empty otherwise. */
  secretStates: Record<'claudeSubscriptionToken' | 'codexApiKey' | 'xaiApiKey', SecretState>;
  /** Whether Peck, the app at `/peck/`, is served. True where nobody has chosen. */
  peckEnabled: boolean;
  /** How much of the five-hour session window, as a whole percent from 1 to 100, may be used before heavy rows wait. 80 where nobody has chosen. */
  heavyRowThreshold: number;
}

/** What the server says of a stored secret: nothing stored, stored and opens, or stored and this Hatch cannot open it. */
export type SecretState = 'unset' | 'set' | 'unreadable';

/** An edit to any of the settings, or several. A field left out is left alone;
    `''` clears one - the same rule the issues bulk endpoint states. */
export interface HatchSettingsWriteRequest {
  claudeSubscriptionToken?: string;
  codexApiKey?: string;
  xaiApiKey?: string;
  localPersonName?: string;
  defaultMaxTokens?: string;
  defaultMaxTokensPerHour?: string;
  /** Turns Peck on or off. An admin's to send. */
  peckEnabled?: boolean;
  /** The heavy row threshold, a whole percent from 1 to 100. `''` returns it to 80. An admin's to send. */
  heavyRowThreshold?: string;
}

// ---- Backups ----

/** One finished backup on disk. Mirrors BackupCopyDto. */
export interface BackupCopy {
  name: string;
  bytes: number;
  takenAt: string;
}

/** The Backups row in the attention panel: the sentence, and the last copy
    that is known good. */
export interface BackupAttention {
  sentence: string;
  lastSuccessfulAt: string | null;
}

/** What the Backups card shows. Mirrors BackupStatusDto. */
export interface BackupStatus {
  /** Whether a backup folder is set at all. */
  configured: boolean;
  path: string | null;
  keepDays: number;
  lastSuccessfulAt: string | null;
  lastAttemptAt: string | null;
  lastOutcome: 'ok' | 'failed' | 'not-configured' | 'never';
  lastError: string | null;
  folderReadable: boolean;
  folderProblem: string | null;
  copies: BackupCopy[];
}

// ---- The runner ----

/** One platform's `hatch` binary, as this image publishes it. Mirrors RunnerDownloadDto. */
export interface RunnerDownload {
  /** The .NET runtime identifier, which is also what `detectPlatform` answers. */
  rid: string;
  /** What to call it to a person - "macOS (Apple Silicon)", not "osx-arm64". */
  platform: string;
  /** What it lands on disk as: `hatch.exe` on Windows, `hatch` everywhere else. */
  fileName: string;
  /** Where to get it. Named by the server, so the page never builds a path of its own. */
  url: string;
  /** Lowercase hex sha256 of the exact bytes `url` serves. */
  sha256: string;
}

/** What the Runner page draws. Mirrors RunnerDownloadsDto.

    Not `Runner`, which is one running loop on the Runners page: everywhere else
    in Hatch a runner is a process, so the word belongs to that one. */
export interface RunnerDownloads {
  /** The commit this image - and therefore every binary below - was built from. */
  revision: string;
  /** In platform order, and only the ones this build actually published. Empty is a
      possible answer: a `dotnet run` from a checkout has published none. */
  downloads: RunnerDownload[];
}

// ---- The work log ----

/** What one model cost inside one session. Mirrors WorkLogModelUseDto. */
export interface WorkLogModelUse {
  model: string;
  inputTokens: number;
  outputTokens: number;
  cacheCreationTokens: number;
  cacheReadTokens: number;
  /** Dollars, or null when the agent reported no price - unpriced, not free. */
  costUsd: number | null;
}

/** What set a session's model or effort. Mirrors ModelSources. */
export type ModelSource = 'row' | 'override' | 'trunk' | 'local' | 'pick' | 'flag';

/** One agent session against one issue. Mirrors WorkLogEntryDto. */
export interface WorkLogEntry {
  id: number;
  /** What a resume command is built from - see `resumeCommand`, which is what is actually drawn. */
  sessionId: string;
  agent: string | null;
  /** Wall clock either side of the CLI. Deliberately not the same span as
      `durationMs`, which is what the session itself reported. */
  startedAt: string;
  endedAt: string;
  durationMs: number;
  /** Null when the session never said what it did - see `described`. */
  title: string | null;
  summary: string | null;
  /** Whether the session said what it did. On the wire rather than inferred
      from an empty title: "this run never described itself" is a fact about the
      run, and deducing it from an absent string is a client guessing. */
  described: boolean;
  isError: boolean;
  /** How the release that ended the session said it ended - `worked`,
      `dropped` and so on. Null on a row from before the server recorded it, or
      one whose release named none. */
  outcome: string | null;
  /** Why a `dropped` session left the ticket where it found it - `quiet`,
      `run-time` or `error`. Null where no reason was given. */
  reason: string | null;
  turns: number;
  /** Notional API list price, not money that left an account. Secondary to the
      tokens everywhere it is drawn. Dollars, or null when the agent reported
      no price - unpriced, not free. */
  costUsd: number | null;
  inputTokens: number;
  outputTokens: number;
  cacheCreationTokens: number;
  cacheReadTokens: number;
  /** The four, added up on the server so the headline has one definition. */
  totalTokens: number;
  /** The per-model breakdown the four counts are the sum of. Empty on a run
      that ended before the accounting arrived. */
  models: WorkLogModelUse[];
  /** One request per distinct assistant message id. Null on a row posted by an
      older runner, or by a `--quiet` run - neither ever sees the per-message
      stream this is counted from. */
  requests: number | null;
  /** The largest `input + cache creation + cache read` carried by any one
      request. Null for the same reason `requests` can be. */
  peakContextTokens: number | null;
  /** How long the prompt the session was handed was, in characters. Known
      regardless of `--quiet`. */
  promptChars: number | null;
  /** Which of the three tables the playbook this session ran came from.
      Null on a row an older runner wrote, or a hop's. */
  playbookSource: string | null;
  /** The trunk a file-sourced playbook was read from. */
  playbookFileTrunk: string | null;
  /** The sha a file-sourced playbook was read at. */
  playbookFileSha: string | null;
  /** The hash of a file-sourced playbook's contents. */
  playbookFileHash: string | null;
  /** Which playbook the session ran under: a row's id as text, or "types:shape" for a file. */
  playbookKey: string | null;
  /** The column the playbook's transition leaves. */
  playbookFromStatusId: number | null;
  /** The column the playbook's transition enters. */
  playbookToStatusId: number | null;
  /** The issue's type when the session was dispatched. */
  issueType: string | null;
  /** The model the session ran on. */
  playbookModel: string | null;
  /** The effort the session ran at. */
  playbookEffort: string | null;
  /** What set the model. Null on a row posted before this was recorded, which
      is unknown and never the playbook row. */
  modelFrom: ModelSource | null;
  /** What set the effort, read the same way as `modelFrom`. */
  effortFrom: ModelSource | null;
  /** The model the playbook row named, whatever the session ran on. */
  rowModel: string | null;
  /** The effort the playbook row named. */
  rowEffort: string | null;
  /** Which pick lowered a value. Null where no pick did. */
  pickSide: 'planning' | 'coding' | null;
  /** Who set that pick. */
  pickBy: string | null;
  /** The model dispatch chose for the move. Null on a row posted by a CLI built before this existed. */
  dispatchModel: string | null;
  /** Where that model ran: on a local server, as the ordinary model after a
      preferred local one could not be had, or in the cloud. Null on an older row. */
  modelPlacement: 'local' | 'fallback' | 'cloud' | null;
  /** A local model's digest, read before the session started. Null unless it ran locally. */
  modelDigest: string | null;
  /** The files the session read and how often, heaviest first. Empty - never
      null - on a row posted without any. Mirrors WorkLogReadDto. */
  reads: { path: string; count: number }[];
}

/** What an ambition may cost and what it has cost. Mirrors IssueBudgetDto. */
export interface IssueBudget {
  /** The budget in dollars, or null when a person has set none. */
  budgetUsd: number | null;
  /** The priced sessions' sum across the whole tree beneath the ambition. */
  spentUsd: number;
  /** How many sessions carried no price, and so added nothing to `spentUsd`. */
  unpricedSessions: number;
  /** True when there is a budget and `spentUsd` has reached it. */
  spent: boolean;
}

/** What a set of sessions cost, added up. Mirrors WorkLogTotalsDto. */
export interface WorkLogTotals {
  sessions: number;
  /** How many ended badly. Their spend is in the totals either way. */
  errors: number;
  inputTokens: number;
  outputTokens: number;
  cacheCreationTokens: number;
  cacheReadTokens: number;
  totalTokens: number;
  /** The priced rows' sum. An unpriced session adds nothing to it - not zero,
      nothing. */
  costUsd: number;
  /** How many of the sum's rows reported no price - their tokens are in
      totalTokens and their dollars are in nothing. */
  unpricedSessions: number;
  /** Runner wall-clock time summed over the sessions - not CPU time and not the claim's lease. */
  durationMs: number;
}

/** How the consumption report ranks its rows - mirrors the route's `sort`. Each
    is descending: the most consumed, or the most recently active, first. */
export type ConsumptionSort = 'activity' | 'tokens' | 'cost' | 'time';

/** One issue's row in the consumption report: what it and everything beneath it
    consumed inside the window. Mirrors ConsumptionRowDto. */
export interface ConsumptionRow {
  key: string;
  title: string;
  type: IssueType;
  projectKey: string;
  statusId: number;
  /** The nearest row directly above this one, or null. Unused by the flat table. */
  parentKey: string | null;
  totals: WorkLogTotals;
  firstSessionAt: string;
  lastSessionAt: string;
}

/** What each issue of a type consumed over a window, the totals over every one
    that matched, and the first `limit` rows. Mirrors ConsumptionReportDto less
    its `history`, which the graph's story reads. */
export interface ConsumptionReport {
  from: string;
  to: string;
  type: IssueType | 'all';
  sort: ConsumptionSort;
  limit: number;
  /** Issues with a session in the window - more than `rows` when the cap bit. */
  matched: number;
  totals: WorkLogTotals;
  firstSessionAt: string | null;
  lastSessionAt: string | null;
  rows: ConsumptionRow[];
  /** The same filter over the same window, in equal buckets - snapped outward
      onto the bucket grid, so the graph labels itself from here and not from
      `from` and `to`. */
  history: WorkLogHistory;
}

/** An issue's work log. Mirrors WorkLogDto.

    The asymmetry is the point: **entries are the issue's own, totals are the
    subtree's**. An epic showing one session and 1.4M tokens is not a bug, and
    `own` is what lets the page say which number is which. */
export interface WorkLog {
  key: string;
  /** This issue and every descendant, at any depth. */
  totals: WorkLogTotals;
  /** Only the sessions run against this issue. */
  own: WorkLogTotals;
  /** This issue's own sessions, newest first. */
  entries: WorkLogEntry[];
}

/** How a read of the sessions is ranked. Every one of them is descending -
    a leaderboard of the cheapest sessions is a page nobody asked for. Mirrors
    WorkLogSort. */
export type SessionSort = 'tokens' | 'cost' | 'ended' | 'requests' | 'peakContext';

/** One agent session as the leaderboard reads it. Mirrors WorkLogSessionDto.

    Deliberately narrower than `WorkLogEntry` in two places. There is no
    `summary`, which is up to 2000 characters against a hundred rows - the issue
    page is where a session is read at length - and no `models`, because nothing
    here draws a per-model breakdown. */
export interface WorkLogSession {
  id: number;
  /** What a resume command is built from - see `resumeCommand`, which is what is actually drawn. */
  sessionId: string;
  agent: string | null;
  /** The model dispatch chose for the move. Null on a row posted by a CLI built before this existed. */
  dispatchModel: string | null;
  /** Where that model ran: on a local server, as the ordinary model after a
      preferred local one could not be had, or in the cloud. Null on an older row. */
  modelPlacement: 'local' | 'fallback' | 'cloud' | null;
  /** A local model's digest, read before the session started. Null unless it ran locally. */
  modelDigest: string | null;
  /** The issue it was run against, and the issue's own title - both on the wire
      so a row links without a second read. */
  issueKey: string;
  issueTitle: string;
  startedAt: string;
  endedAt: string;
  durationMs: number;
  /** Null when the session never said what it did - see `described`. */
  title: string | null;
  described: boolean;
  isError: boolean;
  turns: number;
  /** Notional API list price, not money that left an account. Dollars, or
      null when the agent reported no price - unpriced, not free. */
  costUsd: number | null;
  inputTokens: number;
  outputTokens: number;
  cacheCreationTokens: number;
  cacheReadTokens: number;
  /** The four, added up on the server so the headline has one definition. */
  totalTokens: number;
  /** One request per distinct assistant message id. Null on a row posted by an
      older runner, or by a `--quiet` run. */
  requests: number | null;
  /** The largest `input + cache creation + cache read` carried by any one
      request. Null for the same reason `requests` can be. */
  peakContextTokens: number | null;
  /** How long the prompt the session was handed was, in characters. Known
      regardless of `--quiet`. */
  promptChars: number | null;
  /** How the session's claim ended - one of the claim outcomes. Null on a row
      from a runner built before outcomes were recorded. */
  outcome: string | null;
  /** The one-line reason the outcome gave, or null when it gave none. */
  reason: string | null;
}

/** The sessions in a range, ranked. Mirrors WorkLogSessionsDto. */
export interface WorkLogSessions {
  /** The range as resolved - and as given, since nothing is snapped on this
      read. Unlike `WorkLogHistory`, there is no bucket grid here. */
  from: string;
  to: string;
  sort: SessionSort;
  /** **The whole filter, not the returned page.** A capped table still adds up
      honestly, and says so by comparing `totals.sessions` with the rows it drew. */
  totals: WorkLogTotals;
  /** The filtered population's own span, *ignoring the range* - null for both
      when nothing has ever been logged under this filter. It is what tells
      "nothing has ever run" apart from "nothing ran in the range you asked
      for". */
  firstSessionAt: string | null;
  lastSessionAt: string | null;
  sessions: WorkLogSession[];
  /** The heaviest sessions by total tokens, descending, whatever `sort` is -
      the same filter as `sessions`. Null unless the request asked for `top`. */
  top: WorkLogSession[] | null;
}

/** One equal slice of the work log's time axis, and what ended inside it.
    Mirrors WorkLogBucketDto.

    A bucket with no sessions carries zeroed totals rather than being left out:
    an hour in which nothing ran is an hour that cost nothing, which is a
    measurement. A poll's history has gaps because a missing reading means
    nobody looked; a work log has none. */
export interface WorkLogBucket {
  start: string;
  end: string;
  totals: WorkLogTotals;
}

/** What the log recorded over a range, in equal buckets. Mirrors
    WorkLogHistoryDto. */
export interface WorkLogHistory {
  /** The requested range **snapped outward onto the bucket grid** - which is
      the one way this read differs from `WorkLogSessions`. A page labels its
      axis from here rather than from what it asked for. */
  from: string;
  to: string;
  /** The size the server used, which may not be the one that was asked for. */
  bucket: 'hour' | 'day';
  /** The whole range, so nobody has to add the buckets up. */
  totals: WorkLogTotals;
  /** The filtered population's own span, ignoring the range - read exactly as
      `WorkLogSessions` reads it. */
  firstSessionAt: string | null;
  lastSessionAt: string | null;
  /** Oldest first, one per bucket, the empty ones included. */
  buckets: WorkLogBucket[];
}

/** One playbook/transition/type/model/effort/outcome/reason/model-source
    combination, and what its sessions cost. Mirrors WorkLogByPlaybookRowDto.

    A row whose nine grouping fields are all null is every session an older
    runner wrote, folded together as the unknown group. */
export interface WorkLogByPlaybookRow {
  /** The stored playbook key, never re-read against the playbook's current
      prompt - null for the older-runner group. */
  playbookKey: string | null;
  fromStatusId: number | null;
  /** The board's *current* name for `fromStatusId`, or null where the id is
      null or no longer names a column. */
  fromStatusName: string | null;
  toStatusId: number | null;
  toStatusName: string | null;
  issueType: string | null;
  model: string | null;
  effort: string | null;
  /** How the sessions' claims ended - one of the claim outcomes, or null for
      sessions that recorded none. */
  outcome: string | null;
  reason: string | null;
  /** What set the model those sessions ran on, or null where unknown. */
  modelFrom: ModelSource | null;
  sessions: number;
  errors: number;
  /** Sessions that never wrote a work-log block. */
  undescribed: number;
  turns: number;
  inputTokens: number;
  outputTokens: number;
  cacheCreationTokens: number;
  cacheReadTokens: number;
  totalTokens: number;
  /** The priced sessions' sum - `unpricedSessions` counts the rest, so this
      reads as a floor. */
  costUsd: number;
  unpricedSessions: number;
  medianPeakContextTokens: number | null;
  maxPeakContextTokens: number | null;
  medianPromptChars: number | null;
}

/** The sessions in a range, folded by the playbook they ran under. Mirrors
    WorkLogByPlaybookDto.

    The range is as given, half-open, the same rule `WorkLogSessions` states.
    Every group in the window comes back - there is no sort and no limit. */
export interface WorkLogByPlaybook {
  from: string;
  to: string;
  /** Heaviest first by total tokens, ties broken on the grouping fields. */
  rows: WorkLogByPlaybookRow[];
}

// ---- Changelog ----

/** The newest window of days that shipped something - `GET /api/changelog`'s whole read. */
export interface ChangelogDto {
  days: ChangelogDayDto[];
  hasOlder: boolean;
  oldest: string | null;
  months: ChangelogMonthDto[];
}

/** One day's worth of closes, split into the epics and everything else. */
export interface ChangelogDayDto {
  date: string;
  features: ChangelogEntryDto[];
  fixes: ChangelogEntryDto[];
}

/** One parentless, closed issue, as a day draws it. */
export interface ChangelogEntryDto {
  key: string;
  title: string;
  type: IssueType;
  projectKey: string;
  releaseNote: string | null;
  closedAt: string;
  descendantCount: number;
}

/** One calendar month and how many issues closed in it. */
export interface ChangelogMonthDto {
  month: string;
  count: number;
}

// ---- Runners ----

/** What a runner is: a loop that will ask again between increments, or a single
    increment that never will. Only the first is worth drawing controls for -
    nothing would ever read them off the second. Mirrors RunnerKinds. */
export type RunnerKind = 'loop' | 'once';

/** What the board has asked a runner to do. Mirrors RunnerStates. */
export type RunnerState = 'running' | 'paused' | 'stopping';

// ---- Conversations ----

/** `idle` with no turn open, `queued` while a turn waits for a runner, `running`
    while a runner has it. */
export type ConversationState = 'idle' | 'queued' | 'running';

/** A runner as a conversation sees it: `idle` can take a turn now, `working` is
    on a ticket, `off` offers no conversations. */
export type ConversationRunnerState = 'idle' | 'working' | 'off';

/** `user` is the person's text, `text` a fragment of the answer, `activity` one
    thing the agent did, `cut` that the runner stopped answering. A turn that
    finishes normally writes no line to say so.

    The last three are no part of any turn: `offer` says the open turn would
    like the runner's machine, `takeover` that the machine was taken, and
    `returned` that it was given back. */
export type ConversationEventKind =
  | 'user'
  | 'activity'
  | 'text'
  | 'error'
  | 'stopped'
  | 'cut'
  | 'offer'
  | 'takeover'
  | 'returned';

/** One line of a transcript. Mirrors ConversationEventDto. `id` is the cursor a
    reader passes as `after`. */
export interface ConversationEvent {
  id: number;
  turnId: string;
  kind: ConversationEventKind;
  body: string;
  at: string;
}

/** One change a turn made to the board, read from the board's own record of it.
    Mirrors ConversationReceiptDto. `turnId` is null where no turn was open. */
export interface ConversationReceipt {
  id: number;
  turnId: string | null;
  verb: string;
  issueKey: string;
  type: string;
  title: string;
  at: string;
}

/** A conversation's open takeover of its runner's machine. Mirrors ConversationTakeoverDto. */
export interface ConversationTakeover {
  /** `asked` while a loop there has yet to stand down, `held` once every one
      has, `returning` while it is being given back. */
  state: 'asked' | 'held' | 'returning';
  /** After the ticket the loop holds, or at once. */
  when: 'after' | 'now';
  askedAt: string;
  /** When every loop had stood down; null before that. */
  heldAt: string | null;
}

/** Mirrors ConversationDto. */
export interface Conversation {
  id: string;
  /** The runner's name; empty where it is gone. */
  runner: string;
  state: ConversationState;
  stopRequested: boolean;
  /** Spent over every ended turn. */
  tokens: number;
  cost: number;
  createdAt: string;
  updatedAt: string;
  /** Oldest first. Null on the list. */
  events: ConversationEvent[] | null;
  /** Empty before a first message. */
  title: string;
  runnerState: ConversationRunnerState;
  /** The ticket a working runner is on. */
  runnerClaimKey: string | null;
  /** The machine the conversation lives on; null until a turn is taken. */
  machine: string | null;
  agent: string | null;
  /** A turn has finished since the person last looked. */
  unseen: boolean;
  /** The runner as this conversation sees it; null on the list, and where no key answers to it. */
  runnerFacts: ConversationRunner | null;
  /** The open turn's runner has gone quiet, before any `cut` line is written. */
  cutOff: boolean;
  /** This conversation's open takeover; null where it has none. */
  takeover: ConversationTakeover | null;
  /** The ticket longest held on the machine a takeover would take from its loop; null where it holds none. */
  hostClaimKey: string | null;
  /** When that ticket was claimed. */
  hostClaimedAt: string | null;
}

/** A runner the caller can start a conversation on. Mirrors ConversationRunnerDto. */
export interface ConversationRunner {
  name: string;
  state: ConversationRunnerState;
  where: string | null;
  agent: string | null;
  claimKey: string | null;
  /** Why an `off` runner offers no conversations. */
  why: string | null;
  /** When a loop of the runner was last heard from. */
  lastSeenAt: string | null;
  /** A session is answering. */
  live: boolean;
  /** Every session offering conversations is paused. */
  paused: boolean;
  /** The earliest time usage is back, where every offering session is out of it. */
  exhaustedUntil: string | null;
  /** `signed-out` or `not-starting`, where every offering session's agent is down. */
  agentDownKind: string | null;
  /** The runner's key is revoked. */
  revoked: boolean;
}

/** A conversation holding a runner: its loop takes no ticket until it is given
    back. Mirrors RunnerTakenOverDto.

    `state` is `held` while the conversation has it and `returning` while the
    loop is putting its tree right after a give-back. `by` is `someone` where
    nobody is named. The conversation's id and title are null for everyone but
    that conversation's own person. */
export interface RunnerTakenOver {
  by: string;
  since: string;
  state: 'held' | 'returning';
  /** Whether the caller may give it back: its owner or an admin, never a key. */
  canGiveBack: boolean;
  conversationId: string | null;
  conversationTitle: string | null;
}

/** One runner: a `go-to-work` or `work` process that has spoken to this Hatch
    lately. Mirrors RunnerDto.

    Nothing here is a copy of a claim. `claimKey` and `line` are read off
    whichever issue the runner holds at the moment of the request, so clearing a
    claim leaves the row idle on the next poll rather than remembering a ticket
    nobody is working. */
export interface Runner {
  /** What it calls itself - a character from the cast list, or `HATCH_RUNNER`'s
      override. Its identity, and the last segment of every URL that reaches it,
      the same string its claims carry. */
  name: string;
  kind: RunnerKind;
  firstSeenAt: string;
  /** The loop's own last word: the newest of its heartbeat and any of its
      sessions' last beats, ended ones too. Null for a key that never beat and
      never had a session, which reads as gone. Never the key's last use - that
      is `lastUsedAt`. Whether a runner is here, gone, or no longer drawn at
      all is arithmetic against this and `goneAfterSeconds`. */
  lastSeenAt: string | null;
  /** The issue it holds right now, or null between increments. */
  claimKey: string | null;
  /** The column name of the issue it holds, or null with no claim. */
  claimStatus: string | null;
  /** The last thing it said: the claim's chatter while it holds one, its own
      last line when it does not. */
  line: string | null;
  lineAt: string | null;
  state: RunnerState;
  /** The epic it has been asked to stay inside, or null for the whole board. */
  under: string | null;
  /** The checkouts this runner is serving, canonical, from its own heartbeat. */
  repositories: string[];
  /** The tags this runner carries - from its own heartbeat until anybody
      writes to it, after which the row is the board's and only a PATCH
      moves it. */
  tags: string[];
  /** The project keys this runner is held to, upper-case; empty is every
      project. A bound on the loop's own work - the merge train ignores it. */
  projects: string[];
  /** Whether this runner refuses work flagged dangerous. A fact from the
      runner's own heartbeat, never edited here. Never null: a row that was
      never told reads false. */
  refusesDangerous: boolean;
  /** The models this runner offers - a fact from its own heartbeat, empty for
      one that has reported none, including an older CLI that predates the
      field. */
  models: string[];
  /** The dependencies this runner has - `id` or `id@version`, from its own
      heartbeat. Mirrors RunnerDto.Has; empty, never null, for one that has
      reported none. */
  has: string[];
  drives: string[];
  /** Whether this runner makes a clone for itself when it lacks one. */
  clones: boolean | null;
  /** Whether this runner was started with do-my-work or --mine - working its owner's tickets only. */
  mine: boolean | null;
  /** The machine and checkout this runner runs from, `host:/path` - drawn under
      the name now that the name is a character and not a path. Null from an
      older CLI that has not sent one yet. */
  where: string | null;
  /** The agent that spawned this process, `claude` today - drawn beside
      `where`. Null from a runner that has not reported one yet. */
  agent: string | null;
  maxRuns: number | null;
  maxSpend: number | null;
  /** The most tokens this runner may spend in all, as the board folds it. Null is no cap. */
  maxTokens: number | null;
  /** The most tokens this runner may spend in any rolling hour. Null is no cap. */
  maxTokensPerHour: number | null;
  /** Where `maxTokens` came from: `none`, `default` or `runner` today. */
  maxTokensSource: string;
  /** Where `maxTokensPerHour` came from: `none`, `default` or `runner` today. */
  maxTokensPerHourSource: string;
  /** Tokens this runner has spent so far. Null from a CLI that has not sent usage yet. */
  tokensUsed: number | null;
  /** Tokens this runner has spent in the last hour. Null from a CLI that has not sent usage yet. */
  tokensLastHour: number | null;
  /** When the hourly cap lifts and the runner resumes on its own. Null when it is not held back. */
  throttledUntil: string | null;
  /** Whether this runner's loop is pulling a model, written on every loop beat. Mirrors RunnerDto.Pulling; optional for a stub that predates it. */
  pulling?: boolean;
  untilAt: string | null;
  /** How long a runner may go unheard from before it is gone - the server's own
      Hatch:RunnerGoneAfterSeconds, carried the way a claim carries its TTL, so
      nothing here has to decide for itself what quiet means. */
  goneAfterSeconds: number;
  /** This runner's own account ran out of usage, and this is when it
      expects to reset - a fact it reports about itself, never a person's to
      set. Null on an ordinary runner, or one that has since cleared it. */
  exhaustedUntil: string | null;
  /** This runner's own agent is not starting, or is signed out, and this is
      when it expects to be checked again - a fact it reports about itself,
      never a person's to set. Null on an ordinary runner, or one that has
      since cleared it. Optional so a stub that predates it still compiles. */
  agentDownUntil?: string | null;
  /** One of `'not-starting'`, `'signed-out'` or `'board-paused'`, read only while `agentDownUntil` is set. */
  agentDownKind?: string | null;
  /** What the agent said, read only while `agentDownUntil` is set. */
  agentDownLine?: string | null;
  /** The owner's name, via the server's actor directory - null for a runner belonging to nobody. */
  for: string | null;
  /** Whether this caller's PATCH would succeed - judged the same way the server's own gate judges it. */
  canControl: boolean;
  /** The owner has turned conversations off on this runner. Mirrors RunnerDto.ConversationsOff. */
  conversationsOff?: boolean;
  /** Whether the caller may flip that switch: the owner alone, an admin included. */
  canSwitchConversations?: boolean;
  /** A conversation holds this runner, or null/absent when none does. */
  takenOver?: RunnerTakenOver | null;
  /** Whether this row is the caller's own - the wall off, or the caller being its owner. Mirrors RunnerDto.Yours; not canControl, which an admin also has on others' rows. */
  yours: boolean;
  /** The increments this loop has run, as it last reported them - a fact about the process, never operator-set. Mirrors RunnerDto.Runs; null until a beat carries it. */
  runs: number | null;
  /** The priced spend of those increments, in dollars. Mirrors RunnerDto.Spent. */
  spent: number | null;
  /** The short name of the machine the runner is on. Mirrors RunnerDto.Host. */
  host: string | null;
  /** The image this runner was started from, baked in by `hatch image build` -
      null for one from the generic image or outside one. Mirrors RunnerDto.Image. */
  image?: string | null;
  /** The standing order this loop has not yet read back, or null. Mirrors RunnerOrderDto. */
  order: { kind: 'work' | 'pass'; key: string | null; by: string | null; at: string | null } | null;
  /** The sha this runner's own build was published from, `'dev'` for an
      unstamped local build, or null from an older CLI that has never reported
      one. Mirrors RunnerDto's Revision. */
  revision: string | null;
  /** The commit sequence number behind `revision`, or null alongside it. */
  sequence: number | null;
  /** When that build was published, or null - mirrors BuildStamp's own
      `builtAt`. */
  builtAt: string | null;
  /** Where this runner's own build sits against the board's, judged the same
      way a client's build is against a replica's. Mirrors RunnerDto's
      BoardDrift. */
  boardDrift: RevisionDrift;
  /** Where this runner's own build sits against its own reported source - the
      checkout's history, not the API. Mirrors RunnerDto's SourceDrift. */
  sourceDrift: RevisionDrift;
  /** Whether the launcher that started this runner is older than the board's own
      build's launcher. The board compares; the page reads. Mirrors RunnerDto's
      LauncherBehind. False where no launcher version was reported. */
  launcherBehind: boolean;
  /** The version of the launcher that started this runner, or null for a loop
      with no launcher. Mirrors RunnerDto's LauncherVersion. */
  launcherVersion?: number | null;
  /** The api key this entry is minted as, or null for a heartbeat no key claims. */
  apiKeyId?: string | null;
  /** The leading characters of the key's own secret, for display only, or null with no key. */
  prefix?: string | null;
  /** When the key was minted, or null with no key. */
  createdAt?: string | null;
  /** When the key was last used, or null with no key or one never used. */
  lastUsedAt?: string | null;
  /** When the key was revoked, or null while it still works or there is no key. */
  revokedAt?: string | null;
  /** Who the key belongs to, or null for a key owned by nobody or no key at all. */
  ownerPersonId?: string | null;
  /** The sessions this key's runner has open, newest first. Mirrors RunnerDto.Sessions; absent on a stub that predates the field. */
  sessions?: RunnerSession[];
  /** When the key's secret was last replaced, or null while it never has been or there is no key. */
  rotatedAt?: string | null;
  /** When this row was retired, or null for one that is not. */
  retiredAt?: string | null;
  /** The name of the row that superseded this one, or null for a row that is not retired. */
  supersededBy?: string | null;
  /** The models this key refuses to be told to run, held on its config row -
      from PUT /runners/{name}/refused-models, never from a heartbeat. Empty,
      never null. Mirrors RunnerDto.RefusedModels. */
  refusedModels: string[];
  /** Which columns this runner works: every one, every one but `statusIds`, or
      only `statusIds`. Optional so a stub that predates it still compiles; absent
      reads as `'all'`. Mirrors RunnerDto.StatusMode. */
  statusMode?: RunnerStatusMode;
  /** The column ids `statusMode` reads against - empty under `'all'`. Ids of
      columns since deleted are dropped on read. Mirrors RunnerDto.StatusIds. */
  statusIds?: number[];
  /** Whether this runner is marked to take work before unmarked runners. Optional so a stub
      that predates it still compiles; absent reads as false. Only a person sets it,
      never the key. Mirrors RunnerDto.Preferred. */
  preferred?: boolean;
  /** The Ollama ids this runner is asked to hold: the local-models table's rows
      that fit its machine, computed on read. Empty, never null - and empty for
      a runner that reports no accelerator memory. Mirrors RunnerDto.Hold. */
  hold: string[];
  /** Whether this runner's commits are signed, the worst over the checkouts it serves:
      `fails` before `off` before `works`. Absent or null where it never said; a word this
      build does not know reads as no answer. Mirrors RunnerDto.Signing. */
  signing?: 'off' | 'works' | 'fails' | null;
  /** What git said, where `signing` is `fails` - one line of at most 200 characters, keys
      masked. Mirrors RunnerDto.SigningWhy. */
  signingWhy?: string | null;
  /** Whether this runner is signed in to its forge, the worst over the checkouts it serves:
      `fails` before `limited` before `works`. Absent or null where it never said; a word this
      build does not know reads as no answer. Mirrors RunnerDto.Forge. */
  forge?: 'works' | 'fails' | 'limited' | null;
  /** What gh said, where `forge` is `fails` - one line of at most 200 characters. Mirrors
      RunnerDto.ForgeWhy. */
  forgeWhy?: string | null;
  /** Until when the forge's rate limit holds, an ISO time, where `forge` is `limited`. Set only
      beside `limited`; the board drops a time that has passed. Mirrors RunnerDto.ForgeUntil. */
  forgeUntil?: string | null;
  /** What this runner cannot do now, one row per kind per checkout it is heard from at.
      Absent from a board that predates it; read as none. Mirrors RunnerDto.Failures. */
  failures?: RunnerFailure[];
  /** The trains this runner is the last to have acted on, beside `drives` and never instead of it.
      Absent from a board that predates it; read as none. Mirrors RunnerDto.ActedOn. */
  actedOn?: RunnerActedOn[];
}

/** One thing a runner could not do, from when it began to when it ended. `kind` is a word
    this build may not know. Mirrors RunnerFailureDto. */
export interface RunnerFailure {
  kind: string;
  where: string | null;
  why: string | null;
  beganAt: string;
  lastReportedAt: string;
  endedAt: string | null;
  /** Keys of the issues a release linked to this failure, newest first, at most twenty. Absent from an older board: read it as none. */
  tickets?: string[];
}

/** What GET /api/runners/{name}/failures answers. Mirrors RunnerFailuresDto. */
export interface RunnerFailures {
  current: RunnerFailure[];
  earlier: RunnerFailure[];
}

/** Whether the part's runner takes passes. Mirrors PartRunnerDto. */
export interface PartRunner {
  /** takes, cannot, too-old or away. */
  state: string;
  /** Why it cannot, set only for cannot. */
  why?: string | null;
}

/** One session beneath a runner: one `go-to-work` loop, so two checkouts
    reporting under one name are one runner with two of these. Only the fields
    the page reads; mirrors RunnerSessionDto. */
export interface RunnerSession {
  id: number;
  where: string | null;
  kind: string;
  host: string | null;
  state: RunnerState;
  startedAt: string;
  lastSeenAt: string;
  /** When the session ended, or null while it is open. */
  endedAt: string | null;
  claimKey: string | null;
  claimStatus?: string | null;
  line?: string | null;
  agent: string | null;
  os: string | null;
  exhaustedUntil: string | null;
  throttledUntil: string | null;
  /** Everything below mirrors the rest of RunnerSessionDto; optional so a stub that predates it still compiles. */
  agentDownUntil?: string | null;
  agentDownKind?: string | null;
  agentDownLine?: string | null;
  lineAt?: string | null;
  under?: string | null;
  maxRuns?: number | null;
  maxSpend?: number | null;
  maxTokens?: number | null;
  maxTokensPerHour?: number | null;
  untilAt?: string | null;
  runs?: number | null;
  spent?: number | null;
  tokensUsed?: number | null;
  tokensLastHour?: number | null;
  usage?: string | null;
  usageReadAt?: string | null;
  usageSource?: string | null;
  usageProbeOff?: string | null;
  /** Whether this session can hold a conversation, and why not where false. Mirrors RunnerSessionDto.Conversations. */
  conversations?: boolean | null;
  conversationsWhy?: string | null;
  /** Whether this session can take a pass, and why not where false. Null: it never said. Mirrors RunnerSessionDto.Passes and PassesWhy. */
  passes?: boolean | null;
  passesWhy?: string | null;
  projects?: string[];
  refusesDangerous?: boolean | null;
  orderKind?: string | null;
  orderKey?: string | null;
  orderedBy?: string | null;
  orderedAt?: string | null;
  arch?: string | null;
  agentVersion?: string | null;
  container?: boolean | null;
  username?: string | null;
  ip?: string | null;
  processStartedAt?: string | null;
  revision?: string | null;
  sequence?: number | null;
  builtAt?: string | null;
  sourceRevision?: string | null;
  sourceSequence?: number | null;
  remotes?: string[];
  clones?: boolean | null;
  mine?: boolean | null;
  standing?: boolean | null;
  /** The image this session was started from, as `Runner.image`. Mirrors RunnerSessionDto.Image. */
  image?: string | null;
  /** The accelerator's memory in bytes, or null where unread or not reported. Mirrors RunnerSessionDto.AcceleratorMemoryBytes. */
  acceleratorMemoryBytes?: number | null;
  /** How many accelerator devices the machine has, or null where unread or not reported. Mirrors RunnerSessionDto.AcceleratorDeviceCount. */
  acceleratorDeviceCount?: number | null;
  /** The accelerator's backend (`cuda`, `rocm`, `metal`, `vulkan` or `none`), or null where not reported. Mirrors RunnerSessionDto.AcceleratorBackend. */
  acceleratorBackend?: string | null;
  /** Whether this session's loop is pulling a model, written on every loop beat. Mirrors RunnerSessionDto.Pulling; optional for a stub that predates it. */
  pulling?: boolean;
}

/** Sent to `PATCH /runners/{name}/sessions/{id}`: the one session's state. Mirrors RunnerSessionPatchRequest. */
export interface RunnerSessionPatchRequest {
  state: RunnerState;
}

/** Sent to `POST /runners`. Omitted `ownerPersonId` defaults to the admin creating it. Mirrors CreateRunnerRequest. */
export interface CreateRunnerRequest {
  name: string;
  ownerPersonId?: string;
}

/** How a runner's column list reads: no list, every column but those, or only those. */
export type RunnerStatusMode = 'all' | 'except' | 'only';

/** What a person asks a runner to do next. Every field is a string, and absent
    / `''` / a value are leave alone / clear / set - the convention the two dates
    on an issue already established. Mirrors RunnerPatchRequest. */
export interface RunnerPatchRequest {
  state?: RunnerState;
  /** The column rule: sent with `statusIds` or not at all - the server refuses one without the other. */
  statusMode?: RunnerStatusMode;
  statusIds?: number[];
  /** The preferred mark: absent leaves it alone. The server refuses it on a runner with no key. */
  preferred?: boolean;
  under?: string;
  maxRuns?: string;
  maxSpend?: string;
  /** A token count (`500k`, `2M`): `''` clears the cap, absent leaves it alone. */
  maxTokens?: string;
  /** A token count per rolling hour: `''` clears the cap, absent leaves it alone. */
  maxTokensPerHour?: string;
  /** An instant (`2026-09-12T17:00:00Z`). Never a bare date: "stop by the 12th"
      would be a midnight in a timezone nobody named. */
  untilAt?: string;
  /** Absent leaves the row's tags alone, an empty list clears the board, a
      list sets it - the one write that reaches a row after its first beat
      has seeded it. */
  tags?: string[];
}

/** A one-off order for a loop: work this ticket, or run one pass. Mirrors RunnerOrderRequest. */
export interface RunnerOrderRequest {
  kind: 'work' | 'pass';
  key?: string;
}

// ---- People ----

export type PersonRole = 'pending' | 'user' | 'admin';

/** One person, as the Users page sees them. Mirrors PersonDto. */
export interface Person {
  id: string;
  name: string;
  role: PersonRole;
  createdAt: string;
  updatedAt: string;
  photoUpdatedAt: string | null;
  sessionCount: number;
  /** From the most recently used identity; null for a person with none. */
  email: string | null;
  provider: string | null;
  lastSignInAt: string | null;
}

/** How much of the board a person sees. Mirrors the server's scope modes. */
export type PersonScopeMode = 'none' | 'all' | 'some';

/** One person's scope. `all` carries every project id, `none` carries none.
    Mirrors PersonScopeDto. */
export interface PersonScope {
  personId: string;
  mode: PersonScopeMode;
  projectIds: number[];
}

/** What a scope change puts. `projectIds` is required under `some` and ignored
    otherwise. */
export interface PersonScopeWriteRequest {
  mode: PersonScopeMode;
  projectIds?: number[];
}

/** What a rename or a role change puts. Both fields are required: an omitted
    role would be a demotion by omission. */
export interface PersonWriteRequest {
  name: string;
  role: PersonRole;
}

/** What the Add user form posts. The email pre-approves that address: the
    person's first Google sign-in lands with this role rather than Pending. */
export interface PersonCreateRequest {
  name?: string;
  email: string;
  role: PersonRole;
}

/** One enrolled device on a person's row. Mirrors PersonSessionDto. */
export interface PersonSession {
  id: string;
  label: string;
  createdAt: string;
  lastSeenAt: string | null;
}

/** A chat workspace Hatch is connected to. Mirrors ChatWorkspaceDto. There is
    no token field: the server never sends one back, only whether it holds one. */
export interface ChatWorkspace {
  id: number;
  provider: string;
  externalId: string;
  name: string;
  hasToken: boolean;
  /** Whether an app-level token is held. As with the bot token, none comes back. */
  hasAppToken: boolean;
  /** An app-level token is held but cannot be opened; it has to be pasted again. */
  appTokenUnreadable: boolean;
  createdAt: string;
  projectIds: number[];
  /** How its messages name an issue's type: an emoji name with `{type}` where the type goes, such as
      `issue-{type}` for custom emoji `:issue-task:` and the rest. Null or absent means the standard
      emoji and the type in words. */
  typeEmoji?: string | null;
  /** The column its chat tickets are born in. Null or absent means the column marked for filing. */
  filingStatusId?: number | null;
  /** The emoji that files a ticket from a message: adding it as a reaction files the message's text.
      Null or absent means no emoji files one. */
  filingEmoji?: string | null;
  /** Whether the app joins every public channel on its own. Absent means it does not. */
  joinPublicChannels?: boolean;
}

/** The caller's link in a chat workspace. Mirrors MeChatLinkDto. `expiresAt`
    is when a waiting link stops working; null once linked. */
export interface MeChatLink {
  id: number;
  state: 'waiting' | 'linked';
  memberName: string;
  expiresAt: string | null;
  /** Whether a failing runner is told to this person here. Mirrors MeChatLinkDto.RunnerFailures. */
  runnerFailures: boolean;
  /** Whether a stuck ticket may be told to this person in a direct message here; off, the project's
      blockers channel is told instead. Mirrors MeChatLinkDto.StuckTickets. */
  stuckTickets: boolean;
  /** What Slack last said when it refused to send to this link, or null until one is refused, and
      again after the next one is sent. Mirrors MeChatLinkDto.LastRefusal. */
  lastRefusal: string | null;
  /** When `lastRefusal` happened, or null alongside it. Mirrors MeChatLinkDto.LastRefusalAt. */
  lastRefusalAt: string | null;
  /** The name of the runner chosen to answer this person's Slack conversations here, or null where none
      is chosen, its key is revoked or it is no longer theirs. Mirrors MeChatLinkDto.AssistantRunner. */
  assistantRunner: string | null;
}

/** A workspace the caller may see, and their link in it. Mirrors MeChatWorkspaceDto. */
export interface MeChatWorkspace {
  id: number;
  name: string;
  link: MeChatLink | null;
}

/** Where the caller's Slack links stand. Mirrors MeChatDto. */
export interface MeChat {
  linksOn: boolean;
  workspaces: MeChatWorkspace[];
}

/** One person's Slack link, as an admin sees it. Mirrors ChatLinkRowDto. No
    member id, conversation id or secret: the server never sends one. */
export interface ChatLinkRow {
  id: number;
  personId: string;
  workspaceId: number;
  workspaceName: string;
  memberName: string;
  state: 'waiting' | 'linked';
  expiresAt: string | null;
}

/** A Slack member to pick oneself from. Mirrors MeChatMemberDto; no email. */
export interface MeChatMember {
  id: string;
  name: string;
  displayName: string | null;
}

/** The member whose email the caller signed in with, or null. Mirrors MeChatSuggestionDto. */
export interface MeChatSuggestion {
  member: MeChatMember | null;
}

/** What is waiting to be sent to one workspace, and what the chat service last
    said. Mirrors ChatWorkspaceDeliveryDto. */
export interface ChatWorkspaceDelivery {
  workspaceId: number;
  waiting: number;
  dropped: number;
  lastSaid: string | null;
  lastSaidAt: string | null;
  failingSince: string | null;
  /** When the listening connection last opened; null until one has. */
  listeningSince: string | null;
  /** When the run of failed attempts to listen began; null while listening works. */
  listenFailingSince: string | null;
  /** The sentence the last failed attempt was refused with; null when none. */
  listenLastSaid: string | null;
}

/** Delivery state for every workspace, and whether messages can link back to a
    ticket. Mirrors ChatDeliveryDto. */
export interface ChatDelivery {
  linksOn: boolean;
  workspaces: ChatWorkspaceDelivery[];
}

/** One channel a workspace's token can see. Mirrors ChatChannelDto. */
export interface ChatChannel {
  id: string;
  name: string;
  isPrivate: boolean;
  isMember: boolean;
}

/** A channel set up as a room. Mirrors ChatRoomDto. `projectIds` is empty under
    `allProjects`, and is the chosen set otherwise. */
export interface ChatRoom {
  id: number;
  workspaceId: number;
  channelId: string;
  channelName: string;
  changelog: boolean;
  questions: boolean;
  problems: boolean;
  unownedProblems: boolean;
  allProjects: boolean;
  projectIds: number[];
  /** Every message a person posts in the channel files a ticket. */
  filesMessages: boolean;
}

/** A room to create. Mirrors ChatRoomCreateRequest. */
export interface ChatRoomCreate {
  channelId: string;
  channelName: string;
  changelog: boolean;
  questions: boolean;
  problems: boolean;
  unownedProblems: boolean;
  allProjects: boolean;
  projectIds?: number[];
  filesMessages?: boolean;
}

/** A change to a room; a field left out stays as it was. Mirrors ChatRoomPatchRequest. */
export interface ChatRoomPatch {
  changelog?: boolean;
  questions?: boolean;
  problems?: boolean;
  unownedProblems?: boolean;
  allProjects?: boolean;
  projectIds?: number[];
  filesMessages?: boolean;
}

/** Whether a test message was delivered, and the sentence if not. A refusal is
    a normal answer, not an error. Mirrors ChatTestResultDto. */
export interface ChatTestResult {
  delivered: boolean;
  reason: string | null;
}

/** The stretch a progress report covers. Mirrors ChatReportCoversDto. */
export interface ChatReportCovers {
  from: string;
  to: string;
}

/** A room's report schedule. `weekday` is the English name in lower case, `at` is `HH:mm` on the
    clock in `timeZone`, `nextPostAt` is an instant. Mirrors ChatReportScheduleDto. */
export interface ChatReportSchedule {
  every: number;
  weekday: string;
  at: string;
  timeZone: string;
  written: 'client' | 'team';
  /** Whether each post also carries the report as a PDF file. */
  attachPdf: boolean;
  setBy: string;
  setAt: string;
  nextPostAt: string;
  nextCovers: ChatReportCovers;
}

/** A room's last scheduled post that was sent. Mirrors ChatReportLastPostDto. */
export interface ChatReportLastPost {
  at: string;
  covers: ChatReportCovers;
}

/** A room that carries a project the caller may see, with its schedule or null.
    Mirrors ChatReportScheduleRowDto. */
export interface ChatReportScheduleRow {
  roomId: number;
  channelName: string;
  workspaceId: number;
  workspaceName: string;
  projects: string[];
  carriesOthers: boolean;
  changelog: boolean;
  questions: boolean;
  problems: boolean;
  schedule: ChatReportSchedule | null;
  lastPost: ChatReportLastPost | null;
}

/** What a schedule that is not saved would do next. Mirrors ChatReportNextPostDto. */
export interface ChatReportNextPost {
  nextPostAt: string;
  nextCovers: ChatReportCovers;
}

/** The fields of a schedule a person sets. Mirrors ChatReportScheduleRequest. */
export interface ChatReportScheduleBody {
  every: number;
  weekday: string;
  at: string;
  timeZone: string;
  written: 'client' | 'team';
  attachPdf: boolean;
}

/** Whether a report was queued, and the sentence where it was not. Mirrors ChatReportPostedDto. */
export interface ChatReportPosted {
  queued: boolean;
  reason?: string;
}

/** A room's flow schedule: a post every `everyHours` from `startsAt` round the clock, the one at
    `startsAt` being the daily one. Mirrors ChatFlowScheduleDto. */
export interface ChatFlowSchedule {
  everyHours: number;
  /** `HH:mm` on the clock in `timeZone`. */
  startsAt: string;
  timeZone: string;
  setBy: string;
  setAt: string;
  nextPostAt: string;
  nextIsDaily: boolean;
}

/** A room that carries a project the caller may see, with its flow schedule or null.
    Mirrors ChatFlowScheduleRowDto. */
export interface ChatFlowScheduleRow {
  roomId: number;
  channelName: string;
  workspaceId: number;
  workspaceName: string;
  projects: string[];
  carriesOthers: boolean;
  schedule: ChatFlowSchedule | null;
}

/** When a flow schedule that is not saved would next post. Mirrors ChatFlowNextPostDto. */
export interface ChatFlowNextPost {
  nextPostAt: string;
  nextIsDaily: boolean;
}

/** The fields of a flow schedule a person sets. Mirrors ChatFlowScheduleRequest. */
export interface ChatFlowScheduleBody {
  everyHours: number;
  startsAt: string;
  timeZone: string;
}

/** A room's readiness schedule: a post every `every` weeks on `weekday` at `at`, leaving out the areas in
    `leaveOut`. Mirrors ChatReadinessScheduleDto. */
export interface ChatReadinessSchedule {
  every: number;
  weekday: string;
  /** `HH:mm` on the clock in `timeZone`. */
  at: string;
  timeZone: string;
  written: 'client' | 'team';
  /** The ids of the areas a post leaves out, ascending. */
  leaveOut: number[];
  attachPdf: boolean;
  setBy: string;
  setAt: string;
  nextPostAt: string;
  /** Where the next post reads what moved from. */
  since: string;
}

/** A room that carries a project the caller may see, with its readiness schedule or null.
    Mirrors ChatReadinessScheduleRowDto. */
export interface ChatReadinessScheduleRow {
  roomId: number;
  channelName: string;
  workspaceId: number;
  workspaceName: string;
  projects: string[];
  carriesOthers: boolean;
  schedule: ChatReadinessSchedule | null;
}

/** When a readiness schedule that is not saved would next post. Mirrors ChatReadinessNextPostDto. */
export interface ChatReadinessNextPost {
  nextPostAt: string;
  since: string;
}

/** The fields of a readiness schedule a person sets. Mirrors ChatReadinessScheduleRequest. */
export interface ChatReadinessScheduleBody {
  every: number;
  weekday: string;
  at: string;
  timeZone: string;
  written: 'client' | 'team';
  leaveOut: number[];
  attachPdf: boolean;
}

/** The app manifest to create the chat app from. Mirrors ChatManifestDto. */
export interface ChatManifest {
  provider: string;
  manifest: string;
}

/** Lines to add to an existing app's manifest, at the place `path` names. Mirrors ChatManifestAdditionDto. */
export interface ChatManifestAddition {
  path: string;
  lines: string;
}

/** What a workspace's app lacks of the manifest, empty when nothing. Mirrors ChatManifestChangesDto. */
export interface ChatManifestChanges {
  additions: ChatManifestAddition[];
}

/** The device answering, and who holds it. Mirrors AuthMeDto; the Users page
    reads only which grant is this browser's. */
export interface AuthMe {
  grantId: string;
  personId: string | null;
}

/** A freshly minted runner's key. Mirrors RunnerMintedDto. */
export interface RunnerMinted {
  runner: Runner;
  secret: string;
}

// ---- Revision ----

/** The four answers a drift comparison can give, mirroring RevisionDrift in
    HatchRevisionInfo.cs - the enum's own member names, PascalCase, because
    Program.cs registers a bare JsonStringEnumConverter with no naming policy
    (see PlanState above for the same rule). `Ahead` must never earn a notice
    the way `Behind` does: during a rolling deploy a page loaded from a new
    replica can have its next request answered by an old one, and a client
    that acts on any difference thrashes between the two until the rollout
    finishes. */
export type RevisionDrift = 'Unknown' | 'Current' | 'Behind' | 'Ahead';

/** Where a calling client's build sits relative to this replica's. Mirrors
    ClientRevisionVerdict in HatchRevisionInfo.cs. */
export interface ClientRevisionVerdict {
  revision: string;
  sequence: number;
  drift: RevisionDrift;
}

/** What commit this replica is running, and how the caller's own build
    compares when it identified itself. Mirrors HatchRevisionInfo.cs.
    `cluster` is typed `unknown` rather than mirrored - see
    ClusterRevisions.cs for the three-level tree, which nothing here draws. */
export interface Revision {
  revision: string;
  sequence: number;
  builtAt: string | null;
  client: ClientRevisionVerdict | null;
  cluster: unknown;
}

/** One row of the board-wide local-models table. Mirrors LocalModelDto; named a row because `LocalModel` is an issue's level. */
export interface LocalModelRow {
  id: number;
  ollamaId: string;
  contextLengthTokens: number;
  memoryFootprintBytes: number;
  createdBy: string;
  createdAt: string;
}

/** A new row for the table. Mirrors LocalModelCreateRequest. */
export interface LocalModelCreateRequest {
  ollamaId: string;
  contextLengthTokens: number;
  memoryFootprintBytes: number;
}

// ---- Merge trains: GET /api/trains ----

/** One who moves a ticket next. Mirrors TrainMoverDto. */
export interface TrainMover {
  kind: string;
  words: string;
}

/** One ticket in a merge train, or in review. Mirrors TrainRowDto. */
export interface TrainRow {
  place: number | null;
  key: string;
  title: string;
  type: string;
  priority: string;
  priorityFrom: string | null;
  tags: string[];
  pullRequestUrl: string | null;
  state: string;
  sentence: string;
  next: TrainMover[];
  landed?: string | null;
  why?: TrainWhy | null;
  steps?: TrainStep[] | null;
  questions?: TrainQuestion[] | null;
  events?: TrainEvent[] | null;
}

/** Where a row stands in its own list, and why. Mirrors TrainWhyDto. */
export interface TrainWhy {
  position: number;
  priority: string;
  priorityFrom: string | null;
  fixesTrunk: boolean;
  sentence: string;
  facts?: TrainWhyFact[] | null;
}

/** One fact the board sorts a row by, and what it came to. Mirrors TrainWhyFactDto. */
export interface TrainWhyFact {
  name: string;
  says: string;
  effect: string;
}

/** One thing that happens to a row on its way to merging. Mirrors TrainStepDto. */
export interface TrainStep {
  actor: TrainMover;
  words: string;
}

/** One question the board asks of a row, and what it found. Mirrors TrainQuestionDto. */
export interface TrainQuestion {
  id: string;
  ask: string;
  status: string;
  answer: string;
  facts: TrainFacts | null;
}

/** The stored check a question's answer rests on. Mirrors TrainFactsDto. */
export interface TrainFacts {
  commit: string | null;
  branch: string | null;
  runner: string | null;
  at: string | null;
  trunk: string | null;
  trunkCommit: string | null;
  trunkMoved: boolean | null;
}

/** One thing that happened to a row's ticket. Mirrors TrainEventDto. */
export interface TrainEvent {
  kind: string;
  actor: string;
  at: string;
  sentence: string;
}

/** The last ticket to reach a trunk. Mirrors TrainArrivalDto. */
export interface TrainArrival {
  key: string;
  mergedBy: string | null;
  at: string;
}

/** One repository's trunk. Mirrors TrainTrunkDto. `build` is one of `passes`, `fails`, `runs`, `unknown`. */
export interface TrainTrunk {
  repository: string;
  trunk: string;
  build: string;
  sha: string | null;
  failing: string[];
  fixKey: string | null;
  arrival: TrainArrival | null;
}

/** A comment, cut short. Mirrors TrainWordsDto. */
export interface TrainWords {
  text: string;
  at: string;
}

/** A merge train's driver. Mirrors TrainDriverDto. */
export interface TrainDriver {
  name: string | null;
  lastHeardAt: string | null;
  lastAct: ProjectTrainAct | null;
  nextInLine: string | null;
  lastWords: TrainWords | null;
  /** The seconds the driver's loop waits between looks at the trains, or null where it never said. */
  mergeIntervalSeconds?: number | null;
}

/** One test a runner must pass to drive a train. Mirrors TrainTestDto. */
export interface TrainTest {
  id: string;
  name: string;
}

/** Where a runner stood on one test: `passed`, `failed` or `not-reached`. A word this build does not know is drawn as it came. */
export type TrainCheck = string;

/** One runner's standing on one project's train. Mirrors TrainRunnerDto. `checks` has one entry for each of `TrainsRead.tests`, in that order. */
export interface TrainRunner {
  name: string;
  runningSince: string | null;
  lastHeardAt: string | null;
  checks: TrainCheck[];
  drives: boolean;
  result: string;
  /** True where it passes every test and no other runner does, so setting it aside would leave nobody to drive. */
  leavesNone?: boolean;
  /** True where a person chose it to drive this project, whether or not it drives now. */
  chosen?: boolean;
}

/** One runner a person set aside from a project's train. Mirrors TrainAsideDto. */
export interface TrainAside {
  runner: string;
  by: string;
  at: string;
}

/** The runner a person chose to drive a project's train, and where it stands. Mirrors TrainChosenDto. */
export interface TrainChosen {
  runner: string;
  by: string;
  at: string;
  drives: boolean;
  /** The id of the first test it fails now, or null where it passes every test. */
  failedTest: string | null;
  result: string;
  /** The runner that drives while the chosen one does not, or null. */
  instead: string | null;
}

/** A loop saying it heard a restart. Mirrors TrainHeardDto. */
export interface TrainHeard {
  runner: string;
  at: string;
}

/** What the driver did after a restart. `kind` is `act` or `comment`. Mirrors TrainRestartNextDto. */
export interface TrainRestartNext {
  kind: string;
  text: string;
  at: string;
}

/** The newest restart of a project's train. Mirrors TrainRestartDto. */
export interface TrainRestart {
  sequence: number;
  by: string;
  at: string;
  heard: TrainHeard[];
  driverSilent: boolean;
  next: TrainRestartNext | null;
}

/** How the board watches a project's head, and when it passes the driver over. Mirrors TrainWatchDto. */
export interface TrainWatch {
  watching: boolean;
  sentence: string;
  headKey: string | null;
  readySince: string | null;
  lastPassedOver: string | null;
  lastPassedOverAt: string | null;
  nextPassOverAt: string | null;
  passOvers: number;
  boundSeconds: number;
}

/** Whether the caller may change who drives. Mirrors TrainPressDto. */
export interface TrainPress {
  may: boolean;
  refusal: string | null;
}

/** Who may drive a project's train, how the board watches it, and who may change that. Mirrors TrainElectionDto. */
export interface TrainElection {
  runners: TrainRunner[];
  watch: TrainWatch;
  press: TrainPress;
  /** The newest restart, or null before the first press. */
  restart?: TrainRestart | null;
  /** How long a loop is given to hear a restart, in seconds. */
  hearSeconds?: number;
  /** The runners a person set aside from this project, oldest first. */
  setAside?: TrainAside[];
  /** The runner a person chose to drive, or null. */
  chosen?: TrainChosen | null;
}

/** One project's merge train. Mirrors TrainDto. `lamp` is one of `standing`, `waiting`, `moving`, `empty`. */
export interface Train {
  project: string;
  lamp: string;
  next: string;
  landsOnTrunk: boolean;
  approvedCount: number;
  trunks: TrainTrunk[];
  driver: TrainDriver;
  approved: TrainRow[];
  review: TrainRow[];
  reviewCount: number;
  boards: string[];
  election: TrainElection;
  /** The approved tickets a person parked: apart from the line, with no place in it. `approvedCount` leaves them out. */
  parked?: TrainRow[] | null;
}

/** The lengths of time the read was built with. Mirrors TrainBoundsDto. */
export interface TrainBounds {
  runnerGoneSeconds: number;
  watchSeconds: number;
  shareSeconds: number;
}

/** Every merge train the caller may see. Mirrors TrainsDto. */
export interface TrainsRead {
  trains: Train[];
  bounds: TrainBounds;
  /** The tests a runner is asked, in the order each runner's `checks` answers them. */
  tests: TrainTest[];
}

// ---- Readiness ----

/** The verdict word a capability stands at. Not `CapabilityState`: that is the Ambitions page's four-state dot. */
export type ReadinessVerdict = 'holds' | 'does_not_hold' | 'cannot_tell' | 'not_checked';

/** One level of the scale. Mirrors ReadinessLevelDto; level 0 is where nothing holds. */
export interface ReadinessLevel {
  level: number;
  name: string;
  stage: string;
  meaning: string;
  proof: string;
}

/** Mirrors ReadinessStageDto. */
export interface ReadinessStage {
  name: string;
  from: number;
  to: number;
  summary: string;
}

/** A capability that does not hold. Mirrors ReadinessBlockerDto. */
export interface ReadinessBlocker {
  capabilityId: number;
  shortName: string;
  state: Exclude<ReadinessVerdict, 'holds'>;
  draft: boolean;
}

/** What stops an area reaching the next level. Mirrors ReadinessStopDto. */
export interface ReadinessStop {
  level: number;
  levelName: string;
  blockers: ReadinessBlocker[];
}

/** An epic that serves a capability. Mirrors ReadinessServedByDto. */
export interface ReadinessServedBy {
  key: string;
  title: string;
}

/** One capability as the readiness read shows it. Mirrors ReadinessCapabilityDto. */
export interface ReadinessCapability {
  id: number;
  shortName: string;
  /** The short name as written; null where `shortName` is the start of the statement. */
  name: string | null;
  statement: string;
  howToTell: string;
  level: number;
  state: ReadinessVerdict;
  /** delivered, not_started, planned, building or in_review. */
  stage: string;
  waitsOnPerson: boolean;
  newestVerdict: CapabilityVerdict | null;
  /** Where it held once and no longer does; null where it holds, or never held. */
  stoppedHoldingAt: string | null;
  ambitionKey: string | null;
  ambitionTitle: string | null;
  servedBy: ReadinessServedBy[];
  /** A key placed it, it sits above its area's goal or in an area with none, and it does not hold. */
  draft: boolean;
}

/** One stage as a project names it; `stage` is the house word. Mirrors ReadinessLadderStageDto. */
export interface ReadinessLadderStage {
  stage: string;
  name: string;
}

/** One level as a project's ladder says it, the house words standing where it is blank. Mirrors ReadinessLadderLevelDto. */
export interface ReadinessLadderLevel {
  level: number;
  name: string;
  meaning: string;
  nameFromLadder: boolean;
  meaningFromLadder: boolean;
  /** none, epic or ambition. */
  files: string;
  design: boolean;
  preApproved: boolean;
}

/** A project's ladder as the readiness read carries it: all four stages and levels 1 to 9. Mirrors ReadinessLadderDto. */
export interface ReadinessLadder {
  version: number;
  stages: ReadinessLadderStage[];
  levels: ReadinessLadderLevel[];
}

/** One area, read on its own. Level and its words are null for a heading. Mirrors ReadinessAreaDto. */
export interface ReadinessArea {
  id: number;
  projectId: number;
  parentId: number | null;
  name: string;
  summary: string | null;
  level: number | null;
  levelName: string | null;
  levelStage: string | null;
  /** The stage as the project's ladder names it, else `levelStage`; null for a heading. */
  stageName?: string | null;
  stops: ReadinessStop | null;
  capabilities: ReadinessCapability[];
  /** The level the area stood at on `since`; null for a heading. */
  levelThen: number | null;
  /** When the level last changed, where that is after `since` and differs from now; null where it did not move. */
  movedAt: string | null;
  /** The level a person set as this area's aim, and the gap to it; null with none, and always for a heading. */
  goal?: ReadinessGoal | null;
  /** A person's line on where the area stands, or null. A heading may carry one; the page does not draw it. */
  note: string | null;
  noteBy: string | null;
  noteAt: string | null;
  /** True where the note was saved before the area's level last changed. */
  noteStale: boolean;
  /** Where a shaping of the area stands, or null with none waiting or under way. An open area's detail says it. */
  shaping?: ReadinessShaping | null;
  /** Where the area's climb to its goal stands; absent for a heading and in a project with no ladder. */
  climb?: ReadinessClimb | null;
  /** The latest value of each name posted on the area, by name; empty where it has none. */
  numbers?: ReadinessNumber[];
  /** What the area's own work has cost, by level. Only the reads that ask for it carry it. */
  cost?: ReadinessAreaCost | null;
}

/** What one area's work has cost, in total and at each level. Mirrors ReadinessAreaCostDto. */
export interface ReadinessAreaCost {
  spentUsd: number;
  unpricedSessions: number;
  /** Levels ascending, then the part no climb filed a level for. A level with no session has no entry. */
  byLevel: ReadinessLevelCost[];
}

/** The part of an area's cost at one level. Mirrors ReadinessLevelCostDto. */
export interface ReadinessLevelCost {
  level: number | null;
  spentUsd: number;
  unpricedSessions: number;
}

/** Everything one area's page draws. Mirrors ReadinessAreaPageDto. */
export interface ReadinessAreaPage {
  readAt: string;
  levels: ReadinessLevel[];
  stages: ReadinessStage[];
  area: ReadinessArea;
  /** The area's project, with every one of its areas: the page's presses read the areas beside and under it. */
  project: ReadinessProject;
  /** The names of the areas above this one, top first. */
  path: string[];
  /** The pitch the area was made from; left out where there is none. */
  pitch?: Pitch | null;
}

/** One number as stored: one per area, name and day. Mirrors AreaNumberDto. */
export interface AreaNumber {
  areaId: number;
  name: string;
  /** `YYYY-MM-DD`. */
  day: string;
  value: number;
  postedBy: string;
  postedAt: string;
}

/** Where an area's climb stands. `open` is true where the area has a climb that has not ended. A climbing one has the
    `level` being worked, with its `issueKey` or the `workKeys` already on the board; a waiting one its `place` in line or
    the `reason`; one at rest may name the tickets the last climb `leftOpen`. Mirrors ReadinessClimbDto. */
export interface ReadinessClimb {
  state: 'climbing' | 'waiting' | 'at_rest';
  open: boolean;
  level: number | null;
  issueKey: string | null;
  workKeys: string[] | null;
  place: number | null;
  reason: string | null;
  leftOpen: string[] | null;
}

/** An ask for an area's next levels. `waiting` has its `place` in the project's filing order, 1 first; `under_way`
    has its ticket's `issueKey`. Mirrors ReadinessShapingDto. */
export interface ReadinessShaping {
  state: 'waiting' | 'under_way';
  place: number | null;
  issueKey: string | null;
  /** The name of who asked, or `a person` where the name is an email. */
  askedBy: string;
  askedAt: string;
}

/** How fast a project's shaping asks are filed and how many wait. `nextMayFileAt` is set only where asks wait and
    the day's limit is filed. Mirrors ReadinessProjectShapingDto. */
export interface ReadinessProjectShaping {
  dailyLimit: number;
  waiting: number;
  nextMayFileAt: string | null;
  /** The shaping tickets the board filed in the last 24 hours, which the limit counts. */
  filedInDay: number;
}

/** What became of one area asked for: `filed` has its `issueKey`; `waiting`, `already` and `refused` have the
    server's `sentence`. Mirrors AreaShapeOutcomeDto. */
export interface AreaShapeOutcome {
  areaId: number;
  outcome: 'filed' | 'waiting' | 'already' | 'refused';
  issueKey?: string | null;
  sentence?: string | null;
}

/** One capability between an area's level and its goal that does not hold yet. Mirrors ReadinessGapDto. */
export interface ReadinessGap {
  capabilityId: number;
  shortName: string;
  level: number;
  state: ReadinessVerdict;
  /** delivered, not_started, planned, building or in_review. */
  stage: string;
  /** True where an ambition drives it or an open epic serves it. False is what putting the gap on the board takes on. */
  covered?: boolean;
}

/** An area's goal. `by` is a `YYYY-MM-DD` day or null; `met` once the area stands at or above the goal's level;
    `pastDate` where the day has gone by with the goal unmet; `nothingWritten` where no capability is written at the
    goal's level or above, so no verdict could ever meet it. Mirrors ReadinessGoalDto. */
export interface ReadinessGoal {
  level: number;
  levelName: string;
  by: string | null;
  met: boolean;
  pastDate: boolean;
  nothingWritten: boolean;
  gap: ReadinessGap[];
  /** The ambition the goal is on the board as: the one driving most of the gap, ties to the lowest number. Null where none. */
  board?: { key: string; title: string; stage: string } | null;
}

/** What `POST /api/areas/{id}/goal/slot` answers: the ambition filed and the capability ids it took on. Mirrors AreaSlotDto. */
export interface AreaSlot {
  key: string;
  title: string;
  carriedIds: number[];
}

/** What sets an area's goal: a level above the area's own, and the day it is wanted by or null. */
export interface AreaGoalRequest {
  level: number;
  by: string | null;
}

/** What PUT /api/areas/goals takes: one level and one day for every area named. A null `level` clears. Mirrors
    AreaGoalsRequest. */
export interface AreaGoalsRequest {
  areaIds: number[];
  level: number | null;
  by: string | null;
}

/** What a batch of goals did: the areas whose goal moved, the areas that already stood so, and the areas refused, each
    with the sentence one goal would answer. Mirrors AreaGoalsResultDto. */
export interface AreaGoalsResult {
  changed: number[];
  unchanged: number[];
  failures: { areaId: number; reason: string }[];
}

/** One call on one pitch, in a batch. Mirrors PitchVerdictBatchItemRequest. */
export interface PitchVerdictBatchItem {
  pitchId: number;
  call: 'yes' | 'yes_design' | 'no';
}

/** What POST /api/pitches/verdicts/batch answers where every verdict went through. Mirrors PitchVerdictBatchResultDto. */
export interface PitchVerdictBatchResult {
  pitches: Pitch[];
  filed: number;
  turnedDown: number;
  recorded: number;
}

/** One project's areas, each top-level area followed by those under it. Mirrors ReadinessProjectDto. */
export interface ReadinessProject {
  id: number;
  key: string;
  name: string;
  areas: ReadinessArea[];
  /** The project's ladder; null where it has none or a cleared one. */
  ladder?: ReadinessLadder | null;
  /** The project's shaping pace. */
  shaping?: ReadinessProjectShaping | null;
  /** The waiting pitches of a project with a ladder: its own first, then those from outside, at most 200. Absent without a ladder. */
  proposals?: ReadinessProposal[] | null;
  /** How many waiting pitches `proposals` leaves out. */
  proposalsMore?: number | null;
  /** How much of the agent allowance is used, in a project with a ladder. Absent without one. */
  allowance?: ReadinessAllowance | null;
  /** The pitches a key started on the allowance in the last seven days, newest first. Absent without a ladder. */
  startedByAgents?: ReadinessStartedPitch[] | null;
}

/** How many pitches a day agents may start in a project, and how many they started. Mirrors ReadinessAllowanceDto. */
export interface ReadinessAllowance {
  perDay: number;
  startedInDay: number;
  /** The owner who set it, or `a person` where that is an email. Null where nobody who is still an owner did. */
  setBy?: string | null;
  /** Whoever set it is no longer an owner, so a key's yes starts nothing. */
  holdsNothing: boolean;
}

/** One pitch a key's yes started. Mirrors ReadinessStartedPitchDto. */
export interface ReadinessStartedPitch {
  pitchId: number;
  title: string;
  /** The API key's name. */
  key: string;
  call: 'yes' | 'yes_design';
  /** The key's own words: plain text, never markdown. */
  reason?: string | null;
  at: string;
  /** The area the pitch was filed as; absent once that area is removed. */
  areaId?: number | null;
  areaName?: string | null;
}

/** One waiting pitch as the readiness read carries it, without its body. Mirrors ReadinessProposalDto. */
export interface ReadinessProposal {
  id: number;
  title: string;
  sourceKind: PitchSourceKind;
  /** The brainstorm's key for a brainstorm, the sender's source name for outside, else who filed it, or `a person` where that is an email. */
  source: string;
  /** How many times the idea has been put. */
  asked: number;
  createdAt: string;
  agents: PitchAgents;
  /** 1 from outside, else 2. */
  level: number;
  levelName: string;
}

/** One thing that happened to an area or a capability of its project, as `GET /api/areas/{id}/events`
    answers it, newest first. Mirrors ProjectEventDto. */
export interface ProjectEvent {
  id: number;
  projectId: number;
  areaId: number | null;
  capabilityId: number | null;
  actor: string;
  kind: string;
  payload: { from?: unknown; to?: unknown; [key: string]: unknown } | null;
  at: string;
}

/** One area as the area routes answer it. Mirrors AreaDto. */
export interface Area {
  id: number;
  projectId: number;
  /** The area it sits under, or null at the top level. An area goes one level deep. */
  parentId: number | null;
  /** 1 to n among the areas that share a parent. */
  position: number;
  name: string;
  /** The name with the area above it first: `Alerts › Email alerts`. */
  fullName: string;
  summary: string | null;
  goalLevel: number | null;
  goalBy: string | null;
  /** Nine counts, index 0 being level 1. */
  capabilitiesByLevel: number[];
  createdBy: string;
  createdAt: string;
  updatedAt: string;
  note: string | null;
  noteBy: string | null;
  noteAt: string | null;
}

/** What POST /api/projects/{id}/areas takes. Left out, `parentId` is the top level and the area goes last. Mirrors
    AreaCreateRequest. */
export interface AreaCreateRequest {
  /** One line, at most 60 characters. */
  name: string;
  /** At most 300 characters. */
  summary?: string;
  parentId?: number;
}

/** What PATCH /api/areas/{id} takes: a field left out is left alone, a blank `summary` clears it. `parentId` must be
    sent as an explicit `null` for the top level - the server tells sent from left out. Mirrors AreaPatchRequest. */
export interface AreaPatchRequest {
  name?: string;
  summary?: string;
  parentId?: number | null;
}

/** What PUT /api/projects/{id}/areas/order takes: every area under one parent, once, in the order wanted. Mirrors
    AreaOrderRequest. */
export interface AreaOrderRequest {
  parentId: number | null;
  ids: number[];
}

/** One name's latest value on an area, beside what it read 7 and 28 days before that day. Mirrors ReadinessNumberDto. */
export interface ReadinessNumber {
  name: string;
  day: string;
  value: number;
  sevenDaysBefore?: number | null;
  twentyEightDaysBefore?: number | null;
}

/** The goal a row of the areas list shows. Mirrors ReadinessRowGoalDto. */
export interface ReadinessRowGoal {
  level: number;
  levelName: string;
  by?: string | null;
  met: boolean;
  pastDate: boolean;
}

/** What an area's work has cost so far. Mirrors ReadinessCostDto. */
export interface ReadinessRowCost {
  spentUsd: number;
  unpricedSessions: number;
}

/** The newest pitch a key's yes started in the last seven days that was filed as an area. Mirrors ReadinessRowStartDto. */
export interface ReadinessRowStart {
  pitchId: number;
  title: string;
  key: string;
  call: 'yes' | 'yes_design';
  at: string;
  /** What the key said when it said yes; left out where it said nothing. */
  reason?: string;
}

/** One row of the areas list: what a row draws and nothing more. A null field is left out of the JSON. Mirrors
    ReadinessRowDto; `ReadinessRow` is the chart's component. */
export interface ReadinessAreaRow {
  kind: 'area' | 'proposal';
  id: number;
  projectKey: string;
  parentId?: number | null;
  name: string;
  /** The names of the areas above, top first. */
  path?: string[];
  heading?: boolean;
  level?: number;
  levelName?: string;
  stageName?: string;
  goal?: ReadinessRowGoal;
  climb?: ReadinessClimb;
  shaping?: ReadinessShaping;
  /** Set where the area waits on a person. */
  waitsOn?: { who: 'person'; why: string };
  startedByAgent?: ReadinessRowStart;
  numbers?: ReadinessNumber[];
  cost?: ReadinessRowCost;
  movedAt?: string;
  /** What a proposal row says of its pitch; an area row has none. Mirrors ReadinessRowProposalDto. */
  proposal?: {
    sourceKind: PitchSourceKind;
    source: string;
    asked: number;
    createdAt: string;
    agents: PitchAgents;
  };
  /** The drafted capabilities the area holds, counted at each level, lowest first; left out where it holds none. */
  drafts?: ReadinessRowDraft[];
}

/** How many drafts an area holds at one level. Mirrors ReadinessRowDraftDto. */
export interface ReadinessRowDraft {
  level: number;
  count: number;
}

/** A person's own saved view of the Steer list: its name and the query string it holds. Mirrors ReadinessViewDto.
    `ReadinessView` is the chart's page. */
export interface SavedReadinessView {
  id: string;
  name: string;
  query: string;
}

/** What every route under `/api/me/readiness-views` answers. Mirrors ReadinessViewListDto. */
export interface SavedReadinessViews {
  /** In the order they were saved. */
  views: SavedReadinessView[];
  /** The view the list opens with, `saved:<id>` or `built:<slug>`; null or left out for none. */
  opens?: string | null;
}

/** A page of `GET /api/readiness/areas`. Mirrors ReadinessAreaListDto. */
export interface ReadinessAreaList {
  readAt: string;
  /** Every row the narrowing matches, not only this page. */
  total: number;
  rows: ReadinessAreaRow[];
  proposals: ReadinessAreaRow[];
  /** Each project with a row on this page or a proposal, by key. */
  projects?: ReadinessAreaProject[];
}

/** What reaching one level usually costs in a project. Mirrors ReadinessUsualCostDto. */
export interface ReadinessUsualCost {
  level: number;
  medianUsd: number;
  areas: number;
}

/** One project of the areas list. A project with no ladder has `id` and `key` alone. Mirrors
    ReadinessAreaProjectDto. */
export interface ReadinessAreaProject {
  id: number;
  key: string;
  areasClimbingAtOnce?: number;
  areasClimbing?: number;
  levelCosts?: ReadinessUsualCost[];
  levelCostDays?: number;
}

/** `GET /api/readiness`. Mirrors ReadinessDto. */
export interface ReadinessRead {
  readAt: string;
  /** The instant each area's `levelThen` is read at. */
  since: string;
  basis: ChangeBasis;
  levels: ReadinessLevel[];
  stages: ReadinessStage[];
  projects: ReadinessProject[];
}
