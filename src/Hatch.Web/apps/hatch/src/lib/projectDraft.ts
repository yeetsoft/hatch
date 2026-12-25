/* The Projects edit dialog's draft, same known/working shape as lib/draft.ts
   but generalized to a record of fields - name, key, and the repositories
   list - rather than one string. Operates on ProjectRepositoryWriteRequest[],
   the PUT shape, like lib/repositories.ts does and for the same reason: a
   newly-added entry has no `canonical` yet. No DOM. */

import { normalizeProjectKey, rekeyObjection } from './projectKey';
import { minutesFromWait, waitFromMinutes, type QuestionLevel, type Wait } from './questionWaits';
import { runnerTagsDraft, runnerTagsRequest, sameTags } from './runnerTags';
import type { Priority } from '../components/PriorityControl';
import type { PreApproval } from '../components/PreApprovalControl';
import type {
  Project,
  ProjectBindsTrackerWriteRequest,
  ProjectStoriesOnEpicsWriteRequest,
  ProjectCheckApprovesMergeWriteRequest,
  OnePullRequestPolicy,
  ProjectNoCodeClosesWriteRequest,
  ProjectRunnersWorkContributionsWriteRequest,
  ProjectFilesContributionsWriteRequest,
  ProjectAllowsUnsignedCommitsWriteRequest,
  ProjectKeysPickModelsWriteRequest,
  ProjectDecisionsLimitWriteRequest,
  ProjectShapingWriteRequest,
  ProjectClimbsWriteRequest,
  ProjectAgentAllowanceWriteRequest,
  ProjectQuestionClockWriteRequest,
  ProjectFeedWriteRequest,
  ProjectOnePrPolicyWriteRequest,
  ProjectLandingWriteRequest,
  ProjectPatchRequest,
  ProjectPriority,
  ProjectPriorityWriteRequest,
  ProjectReflectionWriteRequest,
  ProjectRepoSourcedWriteRequest,
  ProjectRepositoryWriteRequest,
  ProjectRunnerTagsWriteRequest,
  ProjectScreeningWriteRequest,
} from '../types';

export interface ProjectDraft {
  known: {
    name: string;
    key: string;
    color: string | null;
    icon: string | null;
    repositories: ProjectRepositoryWriteRequest[];
    landing: 'pull-request' | 'trunk';
    checksRequired: boolean;
    /** Absent reads as on - see Project.updateBeforeMerge. */
    updateBeforeMerge?: boolean;
    onePullRequest: boolean;
    autoHealBugEnabled: boolean;
    autoHealBugPriority: Priority;
    autoHealBugPreApproval: PreApproval;
    autoHealBugStatusId: number | null;
    autoHealBugModel: string;
    autoHealBugEffort: string;
    repoSourced: boolean;
    bindsTracker: boolean;
    storiesOnEpics: boolean;
    checkApprovesMerge: boolean;
    noCodeCloses: boolean;
    runnersWorkContributions: boolean;
    filesContributions: boolean;
    allowsUnsignedCommits: boolean;
    keysPickModels: boolean;
    /** Absent reads as on - see Project.screensPitches. */
    screensPitches?: boolean;
    onePullRequestPolicy: OnePullRequestPolicy;
    runnerTags: string[];
    reflectionCadenceDays: number | null;
    /** Absent reads as no limit - see Project.decisionsLimit. */
    decisionsLimit?: number | null;
    /** Absent reads as 5 - see Project.shapingDailyLimit. */
    shapingDailyLimit?: number;
    /** Absent reads as 3 - see Project.areasClimbingAtOnce. */
    areasClimbingAtOnce?: number;
    /** Absent reads as 0 - see Project.agentAllowancePerDay. */
    agentAllowancePerDay?: number;
    /** Absent reads as false - see Project.agentAllowanceHoldsNothing. */
    agentAllowanceHoldsNothing?: boolean;
    /** Absent reads as nothing set - see Project.questionClockEasyMinutes. */
    questionClock?: ProjectQuestionClockWriteRequest;
    /** Absent reads as off - see Project.feedFloor. */
    feedFloor: number | null;
    feedBatchSize: number;
    /** Sorted, so two lists of the same columns compare equal. */
    feedColumnIds: number[];
    feedBrief: string;
    feedDailyLimit: number;
  };
  name: string;
  key: string;
  color: string | null;
  icon: string | null;
  repositories: ProjectRepositoryWriteRequest[];
  landing: 'pull-request' | 'trunk';
  checksRequired: boolean;
  /** Absent reads as on - see Project.updateBeforeMerge. */
  updateBeforeMerge?: boolean;
  onePullRequest: boolean;
  autoHealBugEnabled: boolean;
  autoHealBugPriority: Priority;
  autoHealBugPreApproval: PreApproval;
  autoHealBugStatusId: number | null;
  autoHealBugModel: string;
  autoHealBugEffort: string;
  repoSourced: boolean;
  bindsTracker: boolean;
  storiesOnEpics: boolean;
  checkApprovesMerge: boolean;
  noCodeCloses: boolean;
  runnersWorkContributions: boolean;
  filesContributions: boolean;
  allowsUnsignedCommits: boolean;
  keysPickModels: boolean;
  /** Absent reads as on - see Project.screensPitches. */
  screensPitches?: boolean;
  onePullRequestPolicy: OnePullRequestPolicy;
  runnerTags: string;
  /** Held as text, so a blank box reads as off rather than as 0. */
  reflectionCadenceDays: string;
  /** Held as text, so a blank box reads as no limit. Absent reads as blank. */
  decisionsLimit?: string;
  /** Held as text, so what was typed stays through a refusal. Absent reads as 5. */
  shapingDailyLimit?: string;
  /** Held as text, so what was typed stays through a refusal. Absent reads as not edited. */
  areasClimbingAtOnce?: string;
  /** Held as text, so what was typed stays through a refusal. Blank where the allowance holds nothing. Absent reads as not edited. */
  agentAllowancePerDay?: string;
  /** How long each kind of question waits, as typed. Absent reads as nothing set. */
  questionWaits?: { easy: Wait; hard: Wait; awayEasy: Wait; awayHard: Wait; level: QuestionLevel };
  /** Held as text, so a blank box reads as no feed. */
  feedFloor: string;
  feedBatchSize: string;
  feedColumnIds: number[];
  feedBrief: string;
  feedDailyLimit: string;
}

export interface ProjectDraftDiff {
  patch: ProjectPatchRequest | null;
  repositories: ProjectRepositoryWriteRequest[] | null;
}

function sameRepositories(a: ProjectRepositoryWriteRequest[], b: ProjectRepositoryWriteRequest[]): boolean {
  if (a.length !== b.length) return false;
  return a.every(
    (entry, i) =>
      entry.remote === b[i].remote &&
      entry.baseBranch === b[i].baseBranch &&
      (entry.changelog ?? false) === (b[i].changelog ?? false),
  );
}

export function openProjectDraft(project: Project): ProjectDraft {
  const repositories = project.repositories.map(({ remote, baseBranch, changelog }) => ({
    remote,
    baseBranch,
    changelog,
  }));
  const runnerTags = project.runnerTags ?? [];
  return {
    known: {
      name: project.name,
      key: project.key,
      color: project.color,
      icon: project.icon,
      repositories,
      landing: project.landing,
      checksRequired: project.checksRequired,
      updateBeforeMerge: project.updateBeforeMerge ?? true,
      onePullRequest: project.onePullRequest,
      autoHealBugEnabled: project.autoHealBugEnabled,
      autoHealBugPriority: project.autoHealBugPriority,
      autoHealBugPreApproval: project.autoHealBugPreApproval,
      autoHealBugStatusId: project.autoHealBugStatusId,
      autoHealBugModel: project.autoHealBugModel,
      autoHealBugEffort: project.autoHealBugEffort,
      repoSourced: project.repoSourced,
      bindsTracker: project.bindsTracker,
      storiesOnEpics: project.storiesOnEpics,
      checkApprovesMerge: project.checkApprovesMerge,
      noCodeCloses: project.noCodeCloses,
      runnersWorkContributions: project.runnersWorkContributions,
      filesContributions: project.filesContributions,
      allowsUnsignedCommits: project.allowsUnsignedCommits,
      keysPickModels: project.keysPickModels,
      screensPitches: project.screensPitches ?? true,
      onePullRequestPolicy: project.onePullRequestPolicy,
      runnerTags,
      reflectionCadenceDays: project.reflectionCadenceDays,
      decisionsLimit: project.decisionsLimit ?? null,
      shapingDailyLimit: project.shapingDailyLimit ?? DEFAULT_SHAPING_DAILY_LIMIT,
      areasClimbingAtOnce: project.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE,
      agentAllowancePerDay: project.agentAllowancePerDay ?? 0,
      agentAllowanceHoldsNothing: project.agentAllowanceHoldsNothing ?? false,
      questionClock: {
        easyMinutes: project.questionClockEasyMinutes ?? null,
        hardMinutes: project.questionClockHardMinutes ?? null,
        level: project.questionClockLevel ?? null,
        awayEasyMinutes: project.questionClockAwayEasyMinutes ?? null,
        awayHardMinutes: project.questionClockAwayHardMinutes ?? null,
      },
      feedFloor: project.feedFloor ?? null,
      feedBatchSize: project.feedBatchSize ?? 10,
      feedColumnIds: [...(project.feedColumnIds ?? [])].sort((a, b) => a - b),
      feedBrief: project.feedBrief ?? '',
      feedDailyLimit: project.feedDailyLimit ?? 1,
    },
    name: project.name,
    key: project.key,
    color: project.color,
    icon: project.icon,
    repositories,
    landing: project.landing,
    checksRequired: project.checksRequired,
    updateBeforeMerge: project.updateBeforeMerge ?? true,
    onePullRequest: project.onePullRequest,
    autoHealBugEnabled: project.autoHealBugEnabled,
    autoHealBugPriority: project.autoHealBugPriority,
    autoHealBugPreApproval: project.autoHealBugPreApproval,
    autoHealBugStatusId: project.autoHealBugStatusId,
    autoHealBugModel: project.autoHealBugModel,
    autoHealBugEffort: project.autoHealBugEffort,
    repoSourced: project.repoSourced,
    bindsTracker: project.bindsTracker,
    storiesOnEpics: project.storiesOnEpics,
    checkApprovesMerge: project.checkApprovesMerge,
    noCodeCloses: project.noCodeCloses,
    runnersWorkContributions: project.runnersWorkContributions,
    filesContributions: project.filesContributions,
    allowsUnsignedCommits: project.allowsUnsignedCommits,
    keysPickModels: project.keysPickModels,
    screensPitches: project.screensPitches ?? true,
    onePullRequestPolicy: project.onePullRequestPolicy,
    runnerTags: runnerTagsDraft(runnerTags),
    reflectionCadenceDays: project.reflectionCadenceDays === null ? '' : String(project.reflectionCadenceDays),
    decisionsLimit: project.decisionsLimit == null ? '' : String(project.decisionsLimit),
    shapingDailyLimit: String(project.shapingDailyLimit ?? DEFAULT_SHAPING_DAILY_LIMIT),
    areasClimbingAtOnce: String(project.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE),
    agentAllowancePerDay: project.agentAllowanceHoldsNothing ? '' : String(project.agentAllowancePerDay ?? 0),
    questionWaits: {
      easy: waitFromMinutes(project.questionClockEasyMinutes, 'hours'),
      hard: waitFromMinutes(project.questionClockHardMinutes, 'days'),
      awayEasy: waitFromMinutes(project.questionClockAwayEasyMinutes, 'hours'),
      awayHard: waitFromMinutes(project.questionClockAwayHardMinutes, 'days'),
      level: project.questionClockLevel ?? 'build',
    },
    feedFloor: project.feedFloor == null ? '' : String(project.feedFloor),
    feedBatchSize: String(project.feedBatchSize ?? 10),
    feedColumnIds: [...(project.feedColumnIds ?? [])].sort((a, b) => a - b),
    feedBrief: project.feedBrief ?? '',
    feedDailyLimit: String(project.feedDailyLimit ?? 1),
  };
}

/** Why Save is greyed by the key, or null - a key left alone is no objection; a changed one meets the rekey speed bump. */
export function projectDraftKeyObjection(draft: ProjectDraft, confirmation: string): string | null {
  if (normalizeProjectKey(draft.key) === normalizeProjectKey(draft.known.key)) return null;
  return rekeyObjection(draft.known.key, draft.key, confirmation);
}

export function projectDraftDiff(draft: ProjectDraft): ProjectDraftDiff {
  const patchFields: ProjectPatchRequest = {};
  if (draft.name !== draft.known.name) patchFields.name = draft.name;
  if (draft.key !== draft.known.key) patchFields.key = draft.key;
  if (draft.color !== draft.known.color) patchFields.color = draft.color ?? '';
  if (draft.icon !== draft.known.icon) patchFields.icon = draft.icon ?? '';

  return {
    patch: Object.keys(patchFields).length > 0 ? patchFields : null,
    repositories: sameRepositories(draft.repositories, draft.known.repositories) ? null : draft.repositories,
  };
}

/** Why Save sends a landing PUT, or doesn't - a sparse diff the same way projectDraftDiff's patchFields is. */
export function projectLandingDiff(draft: ProjectDraft): ProjectLandingWriteRequest | null {
  const fields: ProjectLandingWriteRequest = {};
  if (draft.landing !== draft.known.landing) fields.landing = draft.landing;
  if (draft.checksRequired !== draft.known.checksRequired) fields.checksRequired = draft.checksRequired;
  const updateBeforeMerge = draft.updateBeforeMerge ?? true;
  if (updateBeforeMerge !== (draft.known.updateBeforeMerge ?? true)) fields.updateBeforeMerge = updateBeforeMerge;
  if (draft.onePullRequest !== draft.known.onePullRequest) fields.onePullRequest = draft.onePullRequest;

  if (draft.autoHealBugEnabled !== draft.known.autoHealBugEnabled) fields.autoHealBugEnabled = draft.autoHealBugEnabled;
  if (draft.autoHealBugEnabled) {
    if (draft.autoHealBugPriority !== draft.known.autoHealBugPriority) fields.autoHealBugPriority = draft.autoHealBugPriority;
    if (draft.autoHealBugPreApproval !== draft.known.autoHealBugPreApproval)
      fields.autoHealBugPreApproval = draft.autoHealBugPreApproval;
    if (draft.autoHealBugStatusId !== draft.known.autoHealBugStatusId) {
      fields.autoHealBugStatusId = draft.autoHealBugStatusId === null ? '' : String(draft.autoHealBugStatusId);
    }
    if (draft.autoHealBugModel !== draft.known.autoHealBugModel) fields.autoHealBugModel = draft.autoHealBugModel;
    if (draft.autoHealBugEffort !== draft.known.autoHealBugEffort) fields.autoHealBugEffort = draft.autoHealBugEffort;
  }

  return Object.keys(fields).length > 0 ? fields : null;
}

/** Its own route and its own request shape - whether the project reads its
    playbooks from its repository, never folded into projectLandingDiff. */
export function projectRepoSourcedDiff(draft: ProjectDraft): ProjectRepoSourcedWriteRequest | null {
  return draft.repoSourced !== draft.known.repoSourced ? { repoSourced: draft.repoSourced } : null;
}

/** Its own route and its own request shape, like projectRepoSourcedDiff -
    whether the project binds the tracker's own repository. */
export function projectBindsTrackerDiff(draft: ProjectDraft): ProjectBindsTrackerWriteRequest | null {
  return draft.bindsTracker !== draft.known.bindsTracker ? { bindsTracker: draft.bindsTracker } : null;
}

/** The board's stories-on-epics flag, or null when it was not changed. */
export function projectStoriesOnEpicsDiff(draft: ProjectDraft): ProjectStoriesOnEpicsWriteRequest | null {
  return draft.storiesOnEpics !== draft.known.storiesOnEpics ? { storiesOnEpics: draft.storiesOnEpics } : null;
}

/** The check-approves-merge flag, or null when it was not changed. */
export function projectCheckApprovesMergeDiff(draft: ProjectDraft): ProjectCheckApprovesMergeWriteRequest | null {
  return draft.checkApprovesMerge !== draft.known.checkApprovesMerge ? { checkApprovesMerge: draft.checkApprovesMerge } : null;
}

/** The no-code-closes flag, or null when it was not changed. */
export function projectNoCodeClosesDiff(draft: ProjectDraft): ProjectNoCodeClosesWriteRequest | null {
  return draft.noCodeCloses !== draft.known.noCodeCloses ? { noCodeCloses: draft.noCodeCloses } : null;
}

/** Whether runners work a contribution's branch, or null when it was not changed. */
export function projectRunnersWorkContributionsDiff(draft: ProjectDraft): ProjectRunnersWorkContributionsWriteRequest | null {
  return draft.runnersWorkContributions !== draft.known.runnersWorkContributions
    ? { runnersWorkContributions: draft.runnersWorkContributions }
    : null;
}

/** Whether outside pull requests are filed as contributions, or null when it was not changed. */
export function projectFilesContributionsDiff(draft: ProjectDraft): ProjectFilesContributionsWriteRequest | null {
  return draft.filesContributions !== draft.known.filesContributions
    ? { filesContributions: draft.filesContributions }
    : null;
}

/** Whether the project allows unsigned commits, or null when it was not changed. */
export function projectAllowsUnsignedCommitsDiff(draft: ProjectDraft): ProjectAllowsUnsignedCommitsWriteRequest | null {
  return draft.allowsUnsignedCommits !== draft.known.allowsUnsignedCommits
    ? { allowsUnsignedCommits: draft.allowsUnsignedCommits }
    : null;
}

/** Whether keys may set or lower picks, or null when it was not changed. */
export function projectKeysPickModelsDiff(draft: ProjectDraft): ProjectKeysPickModelsWriteRequest | null {
  return draft.keysPickModels !== draft.known.keysPickModels ? { keysPickModels: draft.keysPickModels } : null;
}

/** The one-pull-request policy, or null when it was not changed. Its own route
    and request shape, never folded into projectLandingDiff. */
export function projectOnePrPolicyDiff(draft: ProjectDraft): ProjectOnePrPolicyWriteRequest | null {
  return draft.onePullRequestPolicy !== draft.known.onePullRequestPolicy ? { policy: draft.onePullRequestPolicy } : null;
}

/** Its own route and its own request shape, like projectRepoSourcedDiff - an
    object, so no change (null) is told from a change to off ({ cadenceDays:
    null }). A blank box is off; text that is no number is sent as 0, which the
    server refuses as not a positive number of days, rather than as a null that
    would quietly switch the cadence off. */
export function projectReflectionDiff(draft: ProjectDraft): ProjectReflectionWriteRequest | null {
  const trimmed = draft.reflectionCadenceDays.trim();
  const parsed = Number(trimmed);
  const cadenceDays = trimmed === '' ? null : Number.isFinite(parsed) ? parsed : 0;
  return cadenceDays === draft.known.reflectionCadenceDays ? null : { cadenceDays };
}

/** The decisions limit, or null when it was not changed. Its own route and
    request shape, an object so no change (null) is told from clearing the limit
    ({ decisionsLimit: null }). A blank box clears it; text that is no whole
    number is sent as 0, which the server refuses in its own sentence, rather
    than as a null that would quietly clear the limit. */
export function projectDecisionsLimitDiff(draft: ProjectDraft): ProjectDecisionsLimitWriteRequest | null {
  const trimmed = (draft.decisionsLimit ?? '').trim();
  const parsed = Number(trimmed);
  const decisionsLimit = trimmed === '' ? null : Number.isInteger(parsed) ? parsed : 0;
  return decisionsLimit === (draft.known.decisionsLimit ?? null) ? null : { decisionsLimit };
}

/** What a project files a day until an owner sets it; a server that predates the field reads as this. */
export const DEFAULT_SHAPING_DAILY_LIMIT = 5;

/** The shaping daily limit, or null when it was not changed. Text that is no
    whole number, a blank box included, is sent as 0, which the server refuses
    in its own sentence (a shaping daily limit is 1 to 100 shapings). */
export function projectShapingDiff(draft: ProjectDraft): ProjectShapingWriteRequest | null {
  if (draft.shapingDailyLimit === undefined) return null;
  const trimmed = draft.shapingDailyLimit.trim();
  const parsed = Number(trimmed);
  const dailyLimit = Number.isInteger(parsed) ? parsed : 0;
  return dailyLimit === (draft.known.shapingDailyLimit ?? DEFAULT_SHAPING_DAILY_LIMIT) ? null : { dailyLimit };
}

/** How many areas climb at once until an owner sets it; a server that predates the field reads as this. */
export const DEFAULT_AREAS_CLIMBING_AT_ONCE = 3;

/** How many areas climb at once, or null when it was not changed. Text that is
    no whole number, a blank box included, is sent as 0, which the server
    refuses in its own sentence (areas climbing at once is 1 to 100). */
export function projectClimbsDiff(draft: ProjectDraft): ProjectClimbsWriteRequest | null {
  if (draft.areasClimbingAtOnce === undefined) return null;
  const atOnce = wholeNumber(draft.areasClimbingAtOnce.trim());
  return atOnce === (draft.known.areasClimbingAtOnce ?? DEFAULT_AREAS_CLIMBING_AT_ONCE) ? null : { atOnce };
}

/**
 * How many pitches a day an agent's yes may start, or null when it was not
 * changed. 0 is a real setting, so text that is no whole number, a blank box
 * included, is sent as -1, which the server refuses in its own sentence (an
 * agent allowance is 0 to 100 pitches a day). Where the allowance holds nothing
 * the box opens blank: a blank one is left alone, and any number typed, the old
 * one included, sets it again.
 */
export function projectAgentAllowanceDiff(draft: ProjectDraft): ProjectAgentAllowanceWriteRequest | null {
  if (draft.agentAllowancePerDay === undefined) return null;
  const trimmed = draft.agentAllowancePerDay.trim();
  const holdsNothing = draft.known.agentAllowanceHoldsNothing ?? false;
  if (trimmed === '' && holdsNothing) return null;
  const parsed = Number(trimmed);
  const perDay = trimmed !== '' && Number.isInteger(parsed) ? parsed : -1;
  return perDay === (draft.known.agentAllowancePerDay ?? 0) && !holdsNothing ? null : { perDay };
}

/** The question waits, or null when they were not changed. Its own route and
    request shape, an object so no change (null) is told from clearing them
    (all five null). The write is the whole setting, so all four waits and the
    level are sent every time: leaving the away pair out would clear it. Four
    blank waits send all five null, whatever the level says: a level with no
    wait is no clock, and the server refuses it. Only the away pair set is
    valid and still sends the level. */
export function projectQuestionClockDiff(draft: ProjectDraft): ProjectQuestionClockWriteRequest | null {
  const waits = draft.questionWaits;
  if (!waits) return null;
  const easyMinutes = minutesFromWait(waits.easy);
  const hardMinutes = minutesFromWait(waits.hard);
  const awayEasyMinutes = minutesFromWait(waits.awayEasy);
  const awayHardMinutes = minutesFromWait(waits.awayHard);
  const request: ProjectQuestionClockWriteRequest =
    easyMinutes === null && hardMinutes === null && awayEasyMinutes === null && awayHardMinutes === null
      ? { easyMinutes: null, hardMinutes: null, level: null, awayEasyMinutes: null, awayHardMinutes: null }
      : { easyMinutes, hardMinutes, level: waits.level, awayEasyMinutes, awayHardMinutes };
  const known = draft.known.questionClock ?? { easyMinutes: null, hardMinutes: null, level: null };
  return request.easyMinutes === known.easyMinutes &&
    request.hardMinutes === known.hardMinutes &&
    request.level === known.level &&
    request.awayEasyMinutes === (known.awayEasyMinutes ?? null) &&
    request.awayHardMinutes === (known.awayHardMinutes ?? null)
    ? null
    : request;
}

/** Parses a feed box the way projectDecisionsLimitDiff parses its own: text that
    is no whole number is sent as 0, which the server refuses in its own
    sentence, rather than being dropped. */
function wholeNumber(trimmed: string): number {
  const parsed = Number(trimmed);
  return Number.isInteger(parsed) ? parsed : 0;
}

/** The feed, or null when nothing about it changed. Its own route and request
    shape, an object so no change (null) is told from switching the feed off
    ({ floor: null }). A blank floor is off, and the server ignores every other
    field then, so only { floor: null } is sent, and only where a floor was set.
    Text that is no whole number is sent as 0, which the server refuses in its
    own sentence, rather than as a null that would quietly switch the feed off.
    A blank batch size or daily limit is left out, so the server keeps its own. */
export function projectFeedDiff(draft: ProjectDraft): ProjectFeedWriteRequest | null {
  const flooredAt = draft.feedFloor.trim();
  if (flooredAt === '') return draft.known.feedFloor === null ? null : { floor: null };
  const floor = wholeNumber(flooredAt);
  const request: ProjectFeedWriteRequest = { floor };
  let included = false;
  const batch = draft.feedBatchSize.trim();
  if (batch !== '') {
    const batchSize = wholeNumber(batch);
    if (batchSize !== draft.known.feedBatchSize) {
      request.batchSize = batchSize;
      included = true;
    }
  }
  const daily = draft.feedDailyLimit.trim();
  if (daily !== '') {
    const dailyLimit = wholeNumber(daily);
    if (dailyLimit !== draft.known.feedDailyLimit) {
      request.dailyLimit = dailyLimit;
      included = true;
    }
  }
  const columnIds = [...draft.feedColumnIds].sort((a, b) => a - b);
  if (columnIds.length !== draft.known.feedColumnIds.length || columnIds.some((id, i) => id !== draft.known.feedColumnIds[i])) {
    request.columnIds = columnIds;
    included = true;
  }
  if (draft.feedBrief !== draft.known.feedBrief) {
    request.brief = draft.feedBrief;
    included = true;
  }
  return floor === draft.known.feedFloor && !included ? null : request;
}

/** True while the draft sets a cadence and leaves a no-code declaration unable
    to close the ticket: each reflection, and each hypothesis it files, then
    waits in review for a person. Read from the draft, not the saved project, so
    the line it drives comes and goes as either control changes. A cadence is set
    when the trimmed box is a finite number above zero - the same boxes the
    server would refuse otherwise. */
export function reflectionWaitsForPerson(draft: Pick<ProjectDraft, 'reflectionCadenceDays' | 'noCodeCloses'>): boolean {
  const trimmed = draft.reflectionCadenceDays.trim();
  const days = Number(trimmed);
  return trimmed !== '' && Number.isFinite(days) && days > 0 && !draft.noCodeCloses;
}

/** True while the draft sets a feed floor and leaves a no-code declaration unable
    to close the ticket: each brainstorm then waits in review for a person. Read
    from the draft, like reflectionWaitsForPerson, and a floor is set on the same
    terms - a finite number above zero in the trimmed box. */
export function feedWaitsForPerson(draft: Pick<ProjectDraft, 'feedFloor' | 'noCodeCloses'>): boolean {
  const trimmed = draft.feedFloor.trim();
  const floor = Number(trimmed);
  return trimmed !== '' && Number.isFinite(floor) && floor > 0 && !draft.noCodeCloses;
}

/** True while runners read pitches and a no-code declaration cannot close the
    ticket: each screening then waits in review for a person. Read from the draft,
    like reflectionWaitsForPerson, so the line it drives comes and goes as either
    box is ticked. Absent reads as on. */
export function screeningWaitsForPerson(draft: Pick<ProjectDraft, 'screensPitches' | 'noCodeCloses'>): boolean {
  return (draft.screensPitches ?? true) && !draft.noCodeCloses;
}

/** Its own route and its own request shape - null while the box stands as it was opened. */
export function projectScreeningDiff(draft: ProjectDraft): ProjectScreeningWriteRequest | null {
  const on = draft.screensPitches ?? true;
  return on === (draft.known.screensPitches ?? true) ? null : { on };
}

/** Its own route and its own request shape, like projectRepoSourcedDiff -
    compared against the committed list, not the raw textarea text, so a
    stray blank line in the box is not a change; order still matters,
    matching PutRunnerTags' own SequenceEqual on the server. */
export function projectRunnerTagsDiff(draft: ProjectDraft): ProjectRunnerTagsWriteRequest | null {
  const tags = runnerTagsRequest(draft.runnerTags);
  return sameTags(tags, draft.known.runnerTags) ? null : { tags };
}

/** The level is held beside the draft, not in it, so it has its own diff: a
    write only when the held level is not the one the project was opened at. */
export function projectPriorityDiff(held: ProjectPriority, project: Project): ProjectPriorityWriteRequest | null {
  return held === project.priority ? null : { priority: held };
}
