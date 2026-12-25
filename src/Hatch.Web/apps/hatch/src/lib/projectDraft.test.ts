import { describe, expect, it } from 'vitest';
import {
  openProjectDraft,
  projectBindsTrackerDiff,
  projectCheckApprovesMergeDiff,
  projectNoCodeClosesDiff,
  projectRunnersWorkContributionsDiff,
  projectFilesContributionsDiff,
  projectAllowsUnsignedCommitsDiff,
  projectKeysPickModelsDiff,
  projectOnePrPolicyDiff,
  projectStoriesOnEpicsDiff,
  projectDraftDiff,
  projectDraftKeyObjection,
  projectPriorityDiff,
  projectLandingDiff,
  projectDecisionsLimitDiff,
  projectShapingDiff,
  projectClimbsDiff,
  projectAgentAllowanceDiff,
  projectQuestionClockDiff,
  projectFeedDiff,
  feedWaitsForPerson,
  projectReflectionDiff,
  projectRepoSourcedDiff,
  projectRunnerTagsDiff,
  reflectionWaitsForPerson,
  projectScreeningDiff,
  screeningWaitsForPerson,
  type ProjectDraft,
} from './projectDraft';
import type { OnePullRequestPolicy, Project, ProjectPriority } from '../types';

describe('openProjectDraft', () => {
  it('seeds known and the working fields from a Project', () => {
    const project = {
      id: 1,
      key: 'AER',
      name: 'Aerial',
      issueCount: 0,
      lastIssueNumber: 0,
      createdAt: '2026-01-01',
      color: '#6b7280',
      icon: 'rocket',
      logoUpdatedAt: null,
      repositories: [{ remote: 'a', canonical: 'canonical-a', baseBranch: 'main', changelog: false }],
      members: [],
      canApprove: false,
      canAdminister: false,
      landing: 'pull-request' as const,
      checksRequired: true,
      onePullRequest: false,
      autoHealBugEnabled: false,
      autoHealBugPriority: 'emergency' as const,
      autoHealBugPreApproval: 'express' as const,
      autoHealBugStatusId: null,
      autoHealBugModel: 'fable',
      autoHealBugEffort: 'max',
      repoSourced: false,
      repoSourcedBy: null,
      repoSourcedAt: null,
      bindsTracker: false,
      storiesOnEpics: true,
      checkApprovesMerge: true,
      checkApprovesMergeBy: null,
      checkApprovesMergeAt: null,
      noCodeCloses: true,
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
      keysPickModels: false,
      keysPickModelsBy: null,
      keysPickModelsAt: null,
      onePullRequestPolicy: 'enforced' as const,
      onePullRequestPolicyBy: null,
      onePullRequestPolicyAt: null,
      priority: 'normal' as const,
      priorityBy: null,
      priorityAt: null,
      bindsTrackerBy: null,
      bindsTrackerAt: null,
      reflectionCadenceDays: null,
      reflectionLastPeriodStart: null,
      reflectionNextDueAt: null,
    };

    const draft = openProjectDraft(project);

    expect(draft.name).toBe('Aerial');
    expect(draft.key).toBe('AER');
    expect(draft.checkApprovesMerge).toBe(true);
    expect(draft.noCodeCloses).toBe(true);
    expect(draft.onePullRequestPolicy).toBe('enforced');
    // The Project carries no updateBeforeMerge, as from a server that predates it: it opens as on.
    expect(draft.updateBeforeMerge).toBe(true);
    expect(draft.known).toEqual({
      name: 'Aerial',
      key: 'AER',
      color: '#6b7280',
      icon: 'rocket',
      repositories: [{ remote: 'a', baseBranch: 'main', changelog: false }],
      landing: 'pull-request',
      checksRequired: true,
      updateBeforeMerge: true,
      onePullRequest: false,
      autoHealBugEnabled: false,
      autoHealBugPriority: 'emergency',
      autoHealBugPreApproval: 'express',
      autoHealBugStatusId: null,
      autoHealBugModel: 'fable',
      autoHealBugEffort: 'max',
      repoSourced: false,
      bindsTracker: false,
      storiesOnEpics: true,
      checkApprovesMerge: true,
      noCodeCloses: true,
      runnersWorkContributions: false,
      filesContributions: false,
      allowsUnsignedCommits: true,
      keysPickModels: false,
      screensPitches: true,
      onePullRequestPolicy: 'enforced',
      runnerTags: [],
      reflectionCadenceDays: null,
      feedFloor: null,
      feedBatchSize: 10,
      feedColumnIds: [],
      feedBrief: '',
      feedDailyLimit: 1,
      decisionsLimit: null,
      shapingDailyLimit: 5,
      areasClimbingAtOnce: 3,
      agentAllowancePerDay: 0,
      agentAllowanceHoldsNothing: false,
      questionClock: { easyMinutes: null, hardMinutes: null, level: null, awayEasyMinutes: null, awayHardMinutes: null },
    });
    expect(draft.decisionsLimit).toBe('');

    // A project that holds a limit opens it as text in the box and as a number in known.
    const limited = openProjectDraft({ ...project, decisionsLimit: 6 });
    expect(limited.decisionsLimit).toBe('6');
    expect(limited.known.decisionsLimit).toBe(6);
  });

  it('maps repositories down to remote, baseBranch and changelog, dropping canonical', () => {
    const project = {
      id: 1,
      key: 'AER',
      name: 'Aerial',
      issueCount: 0,
      lastIssueNumber: 0,
      createdAt: '2026-01-01',
      color: null,
      icon: null,
      logoUpdatedAt: null,
      repositories: [{ remote: 'a', canonical: 'canonical-a', baseBranch: null, changelog: false }],
      members: [],
      canApprove: false,
      canAdminister: false,
      landing: 'pull-request' as const,
      checksRequired: true,
      onePullRequest: false,
      autoHealBugEnabled: false,
      autoHealBugPriority: 'emergency' as const,
      autoHealBugPreApproval: 'express' as const,
      autoHealBugStatusId: null,
      autoHealBugModel: 'fable',
      autoHealBugEffort: 'max',
      repoSourced: false,
      repoSourcedBy: null,
      repoSourcedAt: null,
      bindsTracker: false,
      storiesOnEpics: false,
      checkApprovesMerge: false,
      checkApprovesMergeBy: null,
      checkApprovesMergeAt: null,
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
      keysPickModels: false,
      keysPickModelsBy: null,
      keysPickModelsAt: null,
      onePullRequestPolicy: 'optional' as const,
      onePullRequestPolicyBy: null,
      onePullRequestPolicyAt: null,
      priority: 'normal' as const,
      priorityBy: null,
      priorityAt: null,
      bindsTrackerBy: null,
      bindsTrackerAt: null,
      reflectionCadenceDays: null,
      reflectionLastPeriodStart: null,
      reflectionNextDueAt: null,
    };

    const draft = openProjectDraft(project);

    expect(draft.repositories).toEqual([{ remote: 'a', baseBranch: null, changelog: false }]);
  });
});

describe('projectDraftDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main', changelog: false }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };

  it('is empty when nothing changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: null, repositories: null });
  });

  it('carries only name when only name changed', () => {
    const draft: ProjectDraft = { known, name: 'Renamed', key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: { name: 'Renamed' }, repositories: null });
  });

  it('carries only key when only key changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: 'NEW', color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: { key: 'NEW' }, repositories: null });
  });

  it('carries only color when only color changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: '#111827', icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: { color: '#111827' }, repositories: null });
  });

  it('carries only icon when only icon changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: 'comet', repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: { icon: 'comet' }, repositories: null });
  });

  it('sends an empty string to clear color', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: null, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: { color: '' }, repositories: null });
  });

  it('sends an empty string to clear icon', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: null, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectDraftDiff(draft)).toEqual({ patch: { icon: '' }, repositories: null });
  });

  it('reports a change when repositories are reordered despite identical membership', () => {
    const repositories = [
      { remote: 'a', baseBranch: 'main' },
      { remote: 'b', baseBranch: 'dev' },
    ];
    const reorderedKnown = { ...known, repositories };
    const draft: ProjectDraft = {
      known: reorderedKnown,
      name: reorderedKnown.name,
      key: reorderedKnown.key,
      color: reorderedKnown.color,
      icon: reorderedKnown.icon,
      repositories: [repositories[1], repositories[0]],
      landing: reorderedKnown.landing,
      checksRequired: reorderedKnown.checksRequired,
      onePullRequest: false,
      autoHealBugEnabled: reorderedKnown.autoHealBugEnabled,
      autoHealBugPriority: reorderedKnown.autoHealBugPriority,
      autoHealBugPreApproval: reorderedKnown.autoHealBugPreApproval,
      autoHealBugStatusId: reorderedKnown.autoHealBugStatusId, autoHealBugModel: reorderedKnown.autoHealBugModel, autoHealBugEffort: reorderedKnown.autoHealBugEffort,
      repoSourced: reorderedKnown.repoSourced,
      bindsTracker: reorderedKnown.bindsTracker,
      storiesOnEpics: reorderedKnown.storiesOnEpics,
      checkApprovesMerge: reorderedKnown.checkApprovesMerge,
      noCodeCloses: reorderedKnown.noCodeCloses,
      runnersWorkContributions: false,
      filesContributions: false,
      allowsUnsignedCommits: true,
      keysPickModels: false,
      onePullRequestPolicy: 'optional',
      runnerTags: '',
      reflectionCadenceDays: '',
      feedFloor: '',
      feedBatchSize: '10',
      feedColumnIds: [],
      feedBrief: '',
      feedDailyLimit: '1',
    };

    const diff = projectDraftDiff(draft);

    expect(diff.patch).toBeNull();
    expect(diff.repositories).toEqual([
      { remote: 'b', baseBranch: 'dev' },
      { remote: 'a', baseBranch: 'main' },
    ]);
  });

  it.each([
    {
      label: 'an added entry',
      repositories: [{ remote: 'a', baseBranch: 'main' }, { remote: 'b', baseBranch: null }],
    },
    { label: 'a removed entry', repositories: [] },
    { label: 'an edited baseBranch', repositories: [{ remote: 'a', baseBranch: 'develop' }] },
    { label: 'a ticked changelog', repositories: [{ remote: 'a', baseBranch: 'main', changelog: true }] },
  ])('reports a change on $label', ({ repositories }) => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };

    const diff = projectDraftDiff(draft);

    expect(diff.patch).toBeNull();
    expect(diff.repositories).toEqual(repositories);
  });

  it('is unchanged when the working repositories are a freshly-built array with the same entries', () => {
    const draft: ProjectDraft = {
      known,
      name: known.name,
      key: known.key,
      color: known.color,
      icon: known.icon,
      repositories: known.repositories.map((r) => ({ ...r })),
      landing: known.landing,
      checksRequired: known.checksRequired,
      onePullRequest: false,
      autoHealBugEnabled: known.autoHealBugEnabled,
      autoHealBugPriority: known.autoHealBugPriority,
      autoHealBugPreApproval: known.autoHealBugPreApproval,
      autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
      repoSourced: known.repoSourced,
      bindsTracker: known.bindsTracker,
      storiesOnEpics: known.storiesOnEpics,
      checkApprovesMerge: known.checkApprovesMerge,
      noCodeCloses: known.noCodeCloses,
      runnersWorkContributions: known.runnersWorkContributions,
      filesContributions: known.filesContributions,
      allowsUnsignedCommits: true,
      keysPickModels: false,
      onePullRequestPolicy: 'optional',
      runnerTags: '',
      reflectionCadenceDays: '',
      feedFloor: '',
      feedBatchSize: '10',
      feedColumnIds: [],
      feedBrief: '',
      feedDailyLimit: '1',
    };

    expect(projectDraftDiff(draft).repositories).toBeNull();
  });
});

describe('projectLandingDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };

  it('is null when nothing changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toBeNull();
  });

  it('carries only landing when only landing changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: 'trunk', checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ landing: 'trunk' });
  });

  it('carries only checksRequired when only checksRequired changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: false, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ checksRequired: false });
  });

  it('carries both when both changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: 'trunk', checksRequired: false, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ landing: 'trunk', checksRequired: false });
  });

  it('carries only onePullRequest when only onePullRequest changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: true, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ onePullRequest: true });
  });

  it('carries only autoHealBugEnabled when only autoHealBugEnabled changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: false, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugEnabled: false });
  });

  it('carries only autoHealBugPriority when only autoHealBugPriority changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: 'expedited', autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugPriority: 'expedited' });
  });

  it('carries only autoHealBugPreApproval when only autoHealBugPreApproval changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: 'preapproved', autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugPreApproval: 'preapproved' });
  });

  it('carries only autoHealBugStatusId as a string when only autoHealBugStatusId changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: 5, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugStatusId: '5' });
  });

  it('carries only autoHealBugModel when only the model changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: 'opus', autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugModel: 'opus' });
  });

  it('carries only autoHealBugEffort when only the effort changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: 'high', repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugEffort: 'high' });
  });

  it('clears autoHealBugStatusId with an empty string when set back to automatic', () => {
    const withColumn = { ...known, autoHealBugStatusId: 5 };
    const draft: ProjectDraft = { known: withColumn, name: withColumn.name, key: withColumn.key, color: withColumn.color, icon: withColumn.icon, repositories: withColumn.repositories, landing: withColumn.landing, checksRequired: withColumn.checksRequired, onePullRequest: withColumn.onePullRequest, autoHealBugEnabled: withColumn.autoHealBugEnabled, autoHealBugPriority: withColumn.autoHealBugPriority, autoHealBugPreApproval: withColumn.autoHealBugPreApproval, autoHealBugStatusId: null, autoHealBugModel: withColumn.autoHealBugModel, autoHealBugEffort: withColumn.autoHealBugEffort, repoSourced: withColumn.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ autoHealBugStatusId: '' });
  });

  it('ignores autoHealBugPriority, autoHealBugPreApproval and autoHealBugStatusId while the switch is off', () => {
    const off = { ...known, autoHealBugEnabled: false };
    const draft: ProjectDraft = {
      known: off,
      name: off.name,
      key: off.key,
      color: off.color,
      icon: off.icon,
      repositories: off.repositories,
      landing: off.landing,
      checksRequired: off.checksRequired,
      onePullRequest: off.onePullRequest,
      autoHealBugEnabled: false,
      autoHealBugPriority: 'expedited',
      autoHealBugPreApproval: 'preapproved',
      autoHealBugStatusId: 5,
      autoHealBugModel: 'opus',
      autoHealBugEffort: 'high',
      repoSourced: off.repoSourced,
      bindsTracker: off.bindsTracker,
      storiesOnEpics: off.storiesOnEpics,
      checkApprovesMerge: off.checkApprovesMerge,
      noCodeCloses: off.noCodeCloses,
      runnersWorkContributions: false,
      filesContributions: false,
      allowsUnsignedCommits: true,
      keysPickModels: false,
      onePullRequestPolicy: 'optional',
      runnerTags: '',
      reflectionCadenceDays: '',
      feedFloor: '',
      feedBatchSize: '10',
      feedColumnIds: [],
      feedBrief: '',
      feedDailyLimit: '1',
    };
    expect(projectLandingDiff(draft)).toBeNull();
  });

  it('is null when only the one-pull-request policy changed, which has its own route', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'enforced', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toBeNull();
  });

  it('carries only updateBeforeMerge when only it was turned off', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, updateBeforeMerge: false, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ updateBeforeMerge: false });
  });

  it('carries updateBeforeMerge back on against a project that had it off', () => {
    const off = { ...known, updateBeforeMerge: false };
    const draft: ProjectDraft = { known: off, name: off.name, key: off.key, color: off.color, icon: off.icon, repositories: off.repositories, landing: off.landing, checksRequired: off.checksRequired, updateBeforeMerge: true, onePullRequest: off.onePullRequest, autoHealBugEnabled: off.autoHealBugEnabled, autoHealBugPriority: off.autoHealBugPriority, autoHealBugPreApproval: off.autoHealBugPreApproval, autoHealBugStatusId: off.autoHealBugStatusId, autoHealBugModel: off.autoHealBugModel, autoHealBugEffort: off.autoHealBugEffort, repoSourced: off.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toEqual({ updateBeforeMerge: true });
  });

  it('reads a draft with no updateBeforeMerge, from a server that predates it, as on and unchanged', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, updateBeforeMerge: true, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectLandingDiff(draft)).toBeNull();
  });
});

describe('projectRepoSourcedDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };

  it('is null when nothing changed', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectRepoSourcedDiff(draft)).toBeNull();
  });

  it('carries repoSourced when it changed from false to true', () => {
    const draft: ProjectDraft = { known, name: known.name, key: known.key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: true, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectRepoSourcedDiff(draft)).toEqual({ repoSourced: true });
  });

  it('carries repoSourced when it changed from true to false', () => {
    const trueKnown = { ...known, repoSourced: true };
    const draft: ProjectDraft = { known: trueKnown, name: trueKnown.name, key: trueKnown.key, color: trueKnown.color, icon: trueKnown.icon, repositories: trueKnown.repositories, landing: trueKnown.landing, checksRequired: trueKnown.checksRequired, onePullRequest: trueKnown.onePullRequest, autoHealBugEnabled: trueKnown.autoHealBugEnabled, autoHealBugPriority: trueKnown.autoHealBugPriority, autoHealBugPreApproval: trueKnown.autoHealBugPreApproval, autoHealBugStatusId: trueKnown.autoHealBugStatusId, autoHealBugModel: trueKnown.autoHealBugModel, autoHealBugEffort: trueKnown.autoHealBugEffort, repoSourced: false, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' };
    expect(projectRepoSourcedDiff(draft)).toEqual({ repoSourced: false });
  });
});

describe('projectCheckApprovesMergeDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (checkApprovesMerge: boolean, was = false): ProjectDraft => ({
    known: { ...known, checkApprovesMerge: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectCheckApprovesMergeDiff(draftOf(false))).toBeNull();
  });

  it('carries checkApprovesMerge when it was ticked', () => {
    expect(projectCheckApprovesMergeDiff(draftOf(true))).toEqual({ checkApprovesMerge: true });
  });

  it('carries checkApprovesMerge when a known-true project was unticked', () => {
    expect(projectCheckApprovesMergeDiff(draftOf(false, true))).toEqual({ checkApprovesMerge: false });
  });
});

describe('projectNoCodeClosesDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (noCodeCloses: boolean, was = false): ProjectDraft => ({
    known: { ...known, noCodeCloses: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectNoCodeClosesDiff(draftOf(false))).toBeNull();
  });

  it('carries noCodeCloses when it was ticked', () => {
    expect(projectNoCodeClosesDiff(draftOf(true))).toEqual({ noCodeCloses: true });
  });

  it('carries noCodeCloses when a known-true project was unticked', () => {
    expect(projectNoCodeClosesDiff(draftOf(false, true))).toEqual({ noCodeCloses: false });
  });
});

describe('projectRunnersWorkContributionsDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (runnersWorkContributions: boolean, was = false): ProjectDraft => ({
    known: { ...known, runnersWorkContributions: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectRunnersWorkContributionsDiff(draftOf(false))).toBeNull();
  });

  it('carries runnersWorkContributions when it was ticked', () => {
    expect(projectRunnersWorkContributionsDiff(draftOf(true))).toEqual({ runnersWorkContributions: true });
  });

  it('carries runnersWorkContributions when a known-true project was unticked', () => {
    expect(projectRunnersWorkContributionsDiff(draftOf(false, true))).toEqual({ runnersWorkContributions: false });
  });
});

describe('projectFilesContributionsDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (filesContributions: boolean, was = false): ProjectDraft => ({
    known: { ...known, filesContributions: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectFilesContributionsDiff(draftOf(false))).toBeNull();
  });

  it('carries filesContributions when it was ticked', () => {
    expect(projectFilesContributionsDiff(draftOf(true))).toEqual({ filesContributions: true });
  });

  it('carries filesContributions when a known-true project was unticked', () => {
    expect(projectFilesContributionsDiff(draftOf(false, true))).toEqual({ filesContributions: false });
  });
});

describe('projectAllowsUnsignedCommitsDiff', () => {
  const known = {
    name: 'Alpha',
    key: 'ALP',
    color: '#123456',
    icon: 'rocket',
    repositories: [{ remote: 'git@example.com:acme/alpha.git', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (allowsUnsignedCommits: boolean, was = true): ProjectDraft => ({
    known: { ...known, allowsUnsignedCommits: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectAllowsUnsignedCommitsDiff(draftOf(true))).toBeNull();
  });

  it('carries false when a project that allows unsigned commits was unticked', () => {
    expect(projectAllowsUnsignedCommitsDiff(draftOf(false))).toEqual({ allowsUnsignedCommits: false });
  });

  it('carries true when a signed-only project was ticked again', () => {
    expect(projectAllowsUnsignedCommitsDiff(draftOf(true, false))).toEqual({ allowsUnsignedCommits: true });
  });
});

describe('projectKeysPickModelsDiff', () => {
  // The diff reads these two fields alone, so the rest of the draft is left out.
  const at = (keysPickModels: boolean) => ({ known: { keysPickModels: false }, keysPickModels }) as ProjectDraft;

  it('is null when nothing changed', () => {
    expect(projectKeysPickModelsDiff(at(false))).toBeNull();
  });

  it('carries the new value when the box was ticked', () => {
    expect(projectKeysPickModelsDiff(at(true))).toEqual({ keysPickModels: true });
  });
});

describe('projectOnePrPolicyDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (policy: OnePullRequestPolicy, was: OnePullRequestPolicy = 'optional'): ProjectDraft => ({
    known: { ...known, onePullRequestPolicy: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: policy,
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectOnePrPolicyDiff(draftOf('optional'))).toBeNull();
  });

  it('carries enforced when an optional project was moved to enforced', () => {
    expect(projectOnePrPolicyDiff(draftOf('enforced'))).toEqual({ policy: 'enforced' });
  });

  it('carries optional when an enforced project was moved back', () => {
    expect(projectOnePrPolicyDiff(draftOf('optional', 'enforced'))).toEqual({ policy: 'optional' });
  });

  it('is null for an enforced project left enforced', () => {
    expect(projectOnePrPolicyDiff(draftOf('enforced', 'enforced'))).toBeNull();
  });
});

describe('projectBindsTrackerDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (bindsTracker: boolean): ProjectDraft => ({
    known,
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectBindsTrackerDiff(draftOf(false))).toBeNull();
  });

  it('carries bindsTracker when it was ticked', () => {
    expect(projectBindsTrackerDiff(draftOf(true))).toEqual({ bindsTracker: true });
  });
});

describe('projectStoriesOnEpicsDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: true,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const draftOf = (storiesOnEpics: boolean, was = false): ProjectDraft => ({
    known: { ...known, storiesOnEpics: was },
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: false,
    storiesOnEpics,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when nothing changed', () => {
    expect(projectStoriesOnEpicsDiff(draftOf(false))).toBeNull();
  });

  it('carries storiesOnEpics when it was ticked', () => {
    expect(projectStoriesOnEpicsDiff(draftOf(true))).toEqual({ storiesOnEpics: true });
  });

  it('carries storiesOnEpics when a known-true project was unticked', () => {
    expect(projectStoriesOnEpicsDiff(draftOf(false, true))).toEqual({ storiesOnEpics: false });
  });
});

describe('projectDraftKeyObjection', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const withKey = (key: string): ProjectDraft => ({ known, name: known.name, key, color: known.color, icon: known.icon, repositories: known.repositories, landing: known.landing, checksRequired: known.checksRequired, onePullRequest: known.onePullRequest, autoHealBugEnabled: known.autoHealBugEnabled, autoHealBugPriority: known.autoHealBugPriority, autoHealBugPreApproval: known.autoHealBugPreApproval, autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort, repoSourced: known.repoSourced, bindsTracker: false, storiesOnEpics: false, checkApprovesMerge: false, noCodeCloses: false, runnersWorkContributions: false, filesContributions: false, allowsUnsignedCommits: true, keysPickModels: false, onePullRequestPolicy: 'optional', runnerTags: '', reflectionCadenceDays: '', feedFloor: '', feedBatchSize: '10', feedColumnIds: [], feedBrief: '', feedDailyLimit: '1' });

  it('is no objection when the key is unchanged', () => {
    expect(projectDraftKeyObjection(withKey('AER'), '')).toBeNull();
  });

  it('is no objection when the key differs only by case or padding', () => {
    expect(projectDraftKeyObjection(withKey(' aer '), '')).toBeNull();
  });

  it('asks for the old key when the key changed and is unconfirmed', () => {
    expect(projectDraftKeyObjection(withKey('NEW'), '')).toBe('Type AER to confirm.');
  });

  it('is no objection when the key changed and the old key is typed', () => {
    expect(projectDraftKeyObjection(withKey('NEW'), 'aer')).toBeNull();
  });

  it('objects to a changed key that is invalid', () => {
    expect(projectDraftKeyObjection(withKey('1X'), 'AER')).not.toBeNull();
  });
});

describe('projectRunnerTagsDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: ['macos', 'xcode'],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const withTagsField = (runnerTags: string): ProjectDraft => ({
    known,
    name: known.name,
    key: known.key,
    color: known.color,
    icon: known.icon,
    repositories: known.repositories,
    landing: known.landing,
    checksRequired: known.checksRequired,
    onePullRequest: known.onePullRequest,
    autoHealBugEnabled: known.autoHealBugEnabled,
    autoHealBugPriority: known.autoHealBugPriority,
    autoHealBugPreApproval: known.autoHealBugPreApproval,
    autoHealBugStatusId: known.autoHealBugStatusId, autoHealBugModel: known.autoHealBugModel, autoHealBugEffort: known.autoHealBugEffort,
    repoSourced: known.repoSourced,
    bindsTracker: known.bindsTracker,
    storiesOnEpics: known.storiesOnEpics,
    checkApprovesMerge: known.checkApprovesMerge,
    noCodeCloses: known.noCodeCloses,
    runnersWorkContributions: known.runnersWorkContributions,
    filesContributions: known.filesContributions,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional',
    runnerTags,
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when the textarea reparses to the same list as known.runnerTags', () => {
    expect(projectRunnerTagsDiff(withTagsField('macos\nxcode'))).toBeNull();
  });

  it('is null when the only difference is a blank line in the box', () => {
    expect(projectRunnerTagsDiff(withTagsField('macos\n\nxcode\n'))).toBeNull();
  });

  it('carries the new list when it changed', () => {
    expect(projectRunnerTagsDiff(withTagsField('macos\nwindows'))).toEqual({ tags: ['macos', 'windows'] });
  });

  it('carries a reordering of the same tags - order is significant', () => {
    expect(projectRunnerTagsDiff(withTagsField('xcode\nmacos'))).toEqual({ tags: ['xcode', 'macos'] });
  });
});

describe('projectReflectionDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const withCadence = (reflectionCadenceDays: string, knownCadence: number | null): ProjectDraft => ({
    ...known,
    known: { ...known, reflectionCadenceDays: knownCadence },
    runnerTags: '',
    reflectionCadenceDays,
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
  });

  it('is null when the box still shows the known cadence', () => {
    expect(projectReflectionDiff(withCadence('7', 7))).toBeNull();
  });

  it('is null when the box is blank and the cadence was already off', () => {
    expect(projectReflectionDiff(withCadence('', null))).toBeNull();
  });

  it('carries the number when a cadence is set where there was none', () => {
    expect(projectReflectionDiff(withCadence('7', null))).toEqual({ cadenceDays: 7 });
  });

  it('carries the new number when the cadence changed', () => {
    expect(projectReflectionDiff(withCadence(' 14 ', 7))).toEqual({ cadenceDays: 14 });
  });

  it('carries null, not 0, when the box is cleared', () => {
    expect(projectReflectionDiff(withCadence('', 7))).toEqual({ cadenceDays: null });
    expect(projectReflectionDiff(withCadence('   ', 7))).toEqual({ cadenceDays: null });
  });

  it('sends text that is no number as 0, for the server to refuse, never as null', () => {
    expect(projectReflectionDiff(withCadence('weekly', null))).toEqual({ cadenceDays: 0 });
    expect(projectReflectionDiff(withCadence('weekly', 7))).toEqual({ cadenceDays: 0 });
  });
});

describe('reflectionWaitsForPerson', () => {
  const draft = (reflectionCadenceDays: string, noCodeCloses: boolean) => ({ reflectionCadenceDays, noCodeCloses });

  it('is true when a cadence is set and a no-code declaration does not close the ticket', () => {
    expect(reflectionWaitsForPerson(draft('5', false))).toBe(true);
  });

  it('is false when a no-code declaration closes the ticket', () => {
    expect(reflectionWaitsForPerson(draft('5', true))).toBe(false);
  });

  it.each(['', '   ', 'abc', '0', '-3'])('is false when the box holds %j, which sets no cadence', (box) => {
    expect(reflectionWaitsForPerson(draft(box, false))).toBe(false);
  });

  it('reads a padded number as set', () => {
    expect(reflectionWaitsForPerson(draft(' 5 ', false))).toBe(true);
  });
});

describe('projectFeedDiff', () => {
  // A saved project, opened the way the dialog opens it, then edited as text.
  const saved = (feed: Partial<Project> = {}) => openProjectDraft({ repositories: [], runnerTags: [], reflectionCadenceDays: null, ...feed } as unknown as Project);
  const edited = (feed: Partial<Project>, edit: Partial<ProjectDraft>): ProjectDraft => ({ ...saved(feed), ...edit });
  const on = { feedFloor: 5, feedBatchSize: 10, feedColumnIds: [2, 3], feedBrief: 'ideas', feedDailyLimit: 1 };

  it('is null when nothing changed, with the feed on or off', () => {
    expect(projectFeedDiff(saved())).toBeNull();
    expect(projectFeedDiff(saved(on))).toBeNull();
  });

  it('sends only { floor: null } when the floor is blanked against a known floor', () => {
    expect(projectFeedDiff(edited(on, { feedFloor: '', feedBrief: 'changed', feedColumnIds: [] }))).toEqual({ floor: null });
    expect(projectFeedDiff(edited(on, { feedFloor: '   ' }))).toEqual({ floor: null });
  });

  it('is null for a blank floor with none known, though the brief changed', () => {
    expect(projectFeedDiff(edited({}, { feedBrief: 'something' }))).toBeNull();
  });

  it('sends a typed floor alone when nothing else changed', () => {
    expect(projectFeedDiff(edited({}, { feedFloor: ' 4 ' }))).toEqual({ floor: 4 });
    expect(projectFeedDiff(edited(on, { feedFloor: '7' }))).toEqual({ floor: 7 });
  });

  it('includes the columns when they changed, in id order', () => {
    expect(projectFeedDiff(edited(on, { feedColumnIds: [3, 2, 4] }))).toEqual({ floor: 5, columnIds: [2, 3, 4] });
    expect(projectFeedDiff(edited(on, { feedColumnIds: [3, 2] }))).toBeNull();
  });

  it('includes the brief, the batch size and the daily limit when they changed', () => {
    expect(projectFeedDiff(edited(on, { feedBrief: 'other', feedBatchSize: '12', feedDailyLimit: '3' }))).toEqual({
      floor: 5,
      brief: 'other',
      batchSize: 12,
      dailyLimit: 3,
    });
  });

  it('leaves out a blank batch size or daily limit', () => {
    expect(projectFeedDiff(edited(on, { feedBatchSize: '', feedDailyLimit: ' ' }))).toBeNull();
    expect(projectFeedDiff(edited({}, { feedFloor: '4', feedBatchSize: '' }))).toEqual({ floor: 4 });
  });

  it('sends 0 for text that is no whole number, so the server says why', () => {
    expect(projectFeedDiff(edited(on, { feedFloor: 'lots' }))).toEqual({ floor: 0 });
    expect(projectFeedDiff(edited(on, { feedFloor: '2.5' }))).toEqual({ floor: 0 });
    expect(projectFeedDiff(edited(on, { feedBatchSize: 'many' }))).toEqual({ floor: 5, batchSize: 0 });
    expect(projectFeedDiff(edited(on, { feedDailyLimit: '1.5' }))).toEqual({ floor: 5, dailyLimit: 0 });
  });
});

describe('feedWaitsForPerson', () => {
  const draft = (feedFloor: string, noCodeCloses: boolean) => ({ feedFloor, noCodeCloses });

  it('is true when a floor is set and a no-code declaration does not close the ticket', () => {
    expect(feedWaitsForPerson(draft('5', false))).toBe(true);
    expect(feedWaitsForPerson(draft(' 5 ', false))).toBe(true);
  });

  it('is false when a no-code declaration closes the ticket', () => {
    expect(feedWaitsForPerson(draft('5', true))).toBe(false);
  });

  it.each(['', '   ', 'abc', '0', '-3'])('is false when the box holds %j, which sets no floor', (box) => {
    expect(feedWaitsForPerson(draft(box, false))).toBe(false);
  });
});

describe('projectScreeningDiff', () => {
  const saved = (over: Partial<Project> = {}) => openProjectDraft({ repositories: [], runnerTags: [], reflectionCadenceDays: null, ...over } as unknown as Project);

  it('opens ticked when the server says nothing, and is null while it stands', () => {
    expect(saved().screensPitches).toBe(true);
    expect(projectScreeningDiff(saved())).toBeNull();
    expect(projectScreeningDiff(saved({ screensPitches: false }))).toBeNull();
  });

  it('sends { on: false } when a ticked box is cleared', () => {
    expect(projectScreeningDiff({ ...saved({ screensPitches: true }), screensPitches: false })).toEqual({ on: false });
    expect(projectScreeningDiff({ ...saved(), screensPitches: false })).toEqual({ on: false });
  });

  it('sends { on: true } when a cleared box is ticked', () => {
    expect(projectScreeningDiff({ ...saved({ screensPitches: false }), screensPitches: true })).toEqual({ on: true });
  });
});

describe('screeningWaitsForPerson', () => {
  it('is true while runners read and a no-code declaration does not close the ticket', () => {
    expect(screeningWaitsForPerson({ screensPitches: true, noCodeCloses: false })).toBe(true);
    expect(screeningWaitsForPerson({ noCodeCloses: false })).toBe(true);
  });

  it('is false when a no-code declaration closes the ticket, or runners do not read', () => {
    expect(screeningWaitsForPerson({ screensPitches: true, noCodeCloses: true })).toBe(false);
    expect(screeningWaitsForPerson({ screensPitches: false, noCodeCloses: false })).toBe(false);
  });
});

describe('projectPriorityDiff', () => {
  const at = (priority: ProjectPriority) => ({ priority }) as Project;

  it('is null while the held level is the saved one', () => {
    for (const level of ['paused', 'normal', 'expedited'] as const) {
      expect(projectPriorityDiff(level, at(level))).toBeNull();
    }
  });

  it('writes the held level once it differs', () => {
    expect(projectPriorityDiff('paused', at('normal'))).toEqual({ priority: 'paused' });
    expect(projectPriorityDiff('expedited', at('normal'))).toEqual({ priority: 'expedited' });
    expect(projectPriorityDiff('normal', at('paused'))).toEqual({ priority: 'normal' });
    expect(projectPriorityDiff('expedited', at('paused'))).toEqual({ priority: 'expedited' });
  });
});

describe('projectDecisionsLimitDiff', () => {
  const known = {
    name: 'Aerial',
    key: 'AER',
    color: '#6b7280',
    icon: 'rocket',
    repositories: [{ remote: 'a', baseBranch: 'main' }],
    landing: 'pull-request' as const,
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    autoHealBugPriority: 'emergency' as const,
    autoHealBugPreApproval: 'express' as const,
    autoHealBugStatusId: null,
    autoHealBugModel: 'fable',
    autoHealBugEffort: 'max',
    repoSourced: false,
    bindsTracker: false,
    storiesOnEpics: false,
    checkApprovesMerge: false,
    noCodeCloses: false,
    runnersWorkContributions: false,
    filesContributions: false,
    allowsUnsignedCommits: true,
    keysPickModels: false,
    onePullRequestPolicy: 'optional' as const,
    runnerTags: [],
    reflectionCadenceDays: null,
    feedFloor: null,
    feedBatchSize: 10,
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: 1,
  };
  const withLimit = (decisionsLimit: string, knownLimit: number | null): ProjectDraft => ({
    ...known,
    known: { ...known, decisionsLimit: knownLimit },
    runnerTags: '',
    reflectionCadenceDays: '',
    feedFloor: '',
    feedBatchSize: '10',
    feedColumnIds: [],
    feedBrief: '',
    feedDailyLimit: '1',
    decisionsLimit,
  });

  it('is null when the box is untouched, with and without a held limit', () => {
    expect(projectDecisionsLimitDiff(withLimit('', null))).toBeNull();
    expect(projectDecisionsLimitDiff(withLimit('6', 6))).toBeNull();
  });

  it('is null for a draft that carries no limit at all, as the older literals do', () => {
    const draft: ProjectDraft = { ...withLimit('', null), decisionsLimit: undefined };
    expect(projectDecisionsLimitDiff(draft)).toBeNull();
  });

  it('carries the number when a limit is typed where there was none', () => {
    expect(projectDecisionsLimitDiff(withLimit('6', null))).toEqual({ decisionsLimit: 6 });
    expect(projectDecisionsLimitDiff(withLimit(' 8 ', 6))).toEqual({ decisionsLimit: 8 });
  });

  it('carries null, not 0, when the box is cleared', () => {
    expect(projectDecisionsLimitDiff(withLimit('', 6))).toEqual({ decisionsLimit: null });
    expect(projectDecisionsLimitDiff(withLimit('   ', 6))).toEqual({ decisionsLimit: null });
  });

  it('sends 0 for text that is no whole number, so the server says why', () => {
    expect(projectDecisionsLimitDiff(withLimit('0', null))).toEqual({ decisionsLimit: 0 });
    expect(projectDecisionsLimitDiff(withLimit('2.5', null))).toEqual({ decisionsLimit: 0 });
    expect(projectDecisionsLimitDiff(withLimit('abc', null))).toEqual({ decisionsLimit: 0 });
    expect(projectDecisionsLimitDiff(withLimit('abc', 6))).toEqual({ decisionsLimit: 0 });
  });
});

describe('projectShapingDiff', () => {
  const bare = {
    id: 1,
    key: 'AER',
    name: 'Aerial',
    color: null,
    icon: null,
    repositories: [],
    landing: 'pull-request',
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    onePullRequestPolicy: 'optional',
    runnerTags: [],
    reflectionCadenceDays: null,
  } as unknown as Project;
  const withLimit = (typed: string | undefined, held: number | undefined): ProjectDraft => ({
    ...openProjectDraft({ ...bare, shapingDailyLimit: held }),
    shapingDailyLimit: typed,
  });

  it('opens as the held number, and as 5 where the server predates the field', () => {
    expect(openProjectDraft(bare).shapingDailyLimit).toBe('5');
    expect(openProjectDraft({ ...bare, shapingDailyLimit: 12 }).shapingDailyLimit).toBe('12');
  });

  it('is null when the box is untouched, with and without a held limit', () => {
    expect(projectShapingDiff(withLimit('5', undefined))).toBeNull();
    expect(projectShapingDiff(withLimit('12', 12))).toBeNull();
  });

  it('is null for a draft that carries no limit at all, as the older literals do', () => {
    expect(projectShapingDiff(withLimit(undefined, undefined))).toBeNull();
  });

  it('carries the number once it differs, trimmed', () => {
    expect(projectShapingDiff(withLimit('8', undefined))).toEqual({ dailyLimit: 8 });
    expect(projectShapingDiff(withLimit(' 20 ', 12))).toEqual({ dailyLimit: 20 });
  });

  it('sends 0 for text that is no whole number, a blank box included, so the server says why', () => {
    expect(projectShapingDiff(withLimit('', 12))).toEqual({ dailyLimit: 0 });
    expect(projectShapingDiff(withLimit('2.5', 12))).toEqual({ dailyLimit: 0 });
    expect(projectShapingDiff(withLimit('abc', undefined))).toEqual({ dailyLimit: 0 });
  });

  it('leaves 0 and 101 for the server to refuse', () => {
    expect(projectShapingDiff(withLimit('0', 12))).toEqual({ dailyLimit: 0 });
    expect(projectShapingDiff(withLimit('101', 12))).toEqual({ dailyLimit: 101 });
  });
});

describe('projectClimbsDiff', () => {
  const bare = {
    id: 1,
    key: 'AER',
    name: 'Aerial',
    color: null,
    icon: null,
    repositories: [],
    landing: 'pull-request',
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    onePullRequestPolicy: 'optional',
    runnerTags: [],
    reflectionCadenceDays: null,
  } as unknown as Project;
  const withNumber = (typed: string | undefined, held: number | undefined): ProjectDraft => ({
    ...openProjectDraft({ ...bare, areasClimbingAtOnce: held }),
    areasClimbingAtOnce: typed,
  });

  it('opens as the held number, and as 3 where the server predates the field', () => {
    expect(openProjectDraft(bare).areasClimbingAtOnce).toBe('3');
    expect(openProjectDraft({ ...bare, areasClimbingAtOnce: 7 }).areasClimbingAtOnce).toBe('7');
  });

  it('is null when the box is untouched, with and without a held number', () => {
    expect(projectClimbsDiff(withNumber('3', undefined))).toBeNull();
    expect(projectClimbsDiff(withNumber('7', 7))).toBeNull();
  });

  it('is null for a draft that carries no number at all, as the older literals do', () => {
    expect(projectClimbsDiff(withNumber(undefined, undefined))).toBeNull();
  });

  it('carries the number once it differs, trimmed', () => {
    expect(projectClimbsDiff(withNumber('5', undefined))).toEqual({ atOnce: 5 });
    expect(projectClimbsDiff(withNumber(' 20 ', 7))).toEqual({ atOnce: 20 });
  });

  it('sends 0 for text that is no whole number, a blank box included, so the server says why', () => {
    expect(projectClimbsDiff(withNumber('', 7))).toEqual({ atOnce: 0 });
    expect(projectClimbsDiff(withNumber('2.5', 7))).toEqual({ atOnce: 0 });
    expect(projectClimbsDiff(withNumber('abc', undefined))).toEqual({ atOnce: 0 });
  });

  it('leaves 0 and 101 for the server to refuse', () => {
    expect(projectClimbsDiff(withNumber('0', 7))).toEqual({ atOnce: 0 });
    expect(projectClimbsDiff(withNumber('101', 7))).toEqual({ atOnce: 101 });
  });
});

describe('projectAgentAllowanceDiff', () => {
  const bare = {
    id: 1,
    key: 'AER',
    name: 'Aerial',
    color: null,
    icon: null,
    repositories: [],
    landing: 'pull-request',
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    onePullRequestPolicy: 'optional',
    runnerTags: [],
    reflectionCadenceDays: null,
  } as unknown as Project;
  const typed = (value: string | undefined, held: number | undefined, holdsNothing = false): ProjectDraft => ({
    ...openProjectDraft({ ...bare, agentAllowancePerDay: held, agentAllowanceHoldsNothing: holdsNothing }),
    agentAllowancePerDay: value,
  });

  it('opens as the held number, 0 where the server predates the field, and blank where it holds nothing', () => {
    expect(openProjectDraft(bare).agentAllowancePerDay).toBe('0');
    expect(openProjectDraft({ ...bare, agentAllowancePerDay: 7 }).agentAllowancePerDay).toBe('7');
    expect(openProjectDraft({ ...bare, agentAllowancePerDay: 7, agentAllowanceHoldsNothing: true }).agentAllowancePerDay).toBe('');
  });

  it('is null when the number is the held one, or the draft carries none', () => {
    expect(projectAgentAllowanceDiff(typed('0', undefined))).toBeNull();
    expect(projectAgentAllowanceDiff(typed('7', 7))).toBeNull();
    expect(projectAgentAllowanceDiff(typed(undefined, 7))).toBeNull();
  });

  it('carries the number once it differs, 0 included', () => {
    expect(projectAgentAllowanceDiff(typed(' 20 ', 7))).toEqual({ perDay: 20 });
    expect(projectAgentAllowanceDiff(typed('0', 7))).toEqual({ perDay: 0 });
    expect(projectAgentAllowanceDiff(typed('101', 7))).toEqual({ perDay: 101 });
  });

  it('sends -1 for text that is no whole number, a blank box included, so it never reads as 0', () => {
    expect(projectAgentAllowanceDiff(typed('', 7))).toEqual({ perDay: -1 });
    expect(projectAgentAllowanceDiff(typed('', 0))).toEqual({ perDay: -1 });
    expect(projectAgentAllowanceDiff(typed('2.5', 7))).toEqual({ perDay: -1 });
  });

  it('leaves a blank box alone where the allowance holds nothing, and sends any number typed there', () => {
    expect(projectAgentAllowanceDiff(typed('', 7, true))).toBeNull();
    expect(projectAgentAllowanceDiff(typed('7', 7, true))).toEqual({ perDay: 7 });
    expect(projectAgentAllowanceDiff(typed('0', 0, true))).toEqual({ perDay: 0 });
  });
});

describe('projectQuestionClockDiff', () => {
  const bare = {
    id: 1,
    key: 'AER',
    name: 'Aerial',
    color: null,
    icon: null,
    repositories: [],
    landing: 'pull-request',
    checksRequired: true,
    onePullRequest: false,
    autoHealBugEnabled: false,
    onePullRequestPolicy: 'optional',
    runnerTags: [],
    reflectionCadenceDays: null,
  } as unknown as Project;
  const opened = (fields: Partial<Project> = {}) => openProjectDraft({ ...bare, ...fields });
  const set = { questionClockEasyMinutes: 60, questionClockHardMinutes: 1440, questionClockLevel: 'build' as const };

  const awayBlank = { awayEasy: { amount: '', unit: 'hours' as const }, awayHard: { amount: '', unit: 'days' as const } };
  const noAway = { awayEasyMinutes: null, awayHardMinutes: null };

  it('opens blank where nothing is set, and as a number and unit where it is', () => {
    const none = opened();
    expect(none.questionWaits).toEqual({
      easy: { amount: '', unit: 'hours' },
      hard: { amount: '', unit: 'days' },
      ...awayBlank,
      level: 'build',
    });
    expect(none.known.questionClock).toEqual({ easyMinutes: null, hardMinutes: null, level: null, ...noAway });
    const held = opened({ ...set, questionClockLevel: 'merge' });
    expect(held.questionWaits).toEqual({
      easy: { amount: '1', unit: 'hours' },
      hard: { amount: '1', unit: 'days' },
      ...awayBlank,
      level: 'merge',
    });
    expect(held.known.questionClock).toEqual({ easyMinutes: 60, hardMinutes: 1440, level: 'merge', ...noAway });
  });

  it('opens the away pair as a number and unit where it is set', () => {
    const held = opened({ ...set, questionClockAwayEasyMinutes: 120, questionClockAwayHardMinutes: 2880 });
    expect(held.questionWaits).toMatchObject({
      awayEasy: { amount: '2', unit: 'hours' },
      awayHard: { amount: '2', unit: 'days' },
    });
    expect(held.known.questionClock).toMatchObject({ awayEasyMinutes: 120, awayHardMinutes: 2880 });
  });

  it('is null while the waits stand as opened', () => {
    expect(projectQuestionClockDiff(opened())).toBeNull();
    expect(projectQuestionClockDiff(opened(set))).toBeNull();
    expect(projectQuestionClockDiff(opened({ ...set, questionClockAwayEasyMinutes: 120 }))).toBeNull();
  });

  it('is null for a draft that has no waits', () => {
    expect(projectQuestionClockDiff({ ...opened(), questionWaits: undefined })).toBeNull();
  });

  it('sends the minutes and the level when they are set', () => {
    const draft = opened();
    draft.questionWaits = { easy: { amount: '1', unit: 'hours' }, hard: { amount: '1', unit: 'days' }, ...awayBlank, level: 'build' };
    expect(projectQuestionClockDiff(draft)).toEqual({ easyMinutes: 60, hardMinutes: 1440, level: 'build', ...noAway });
    draft.questionWaits = { easy: { amount: '', unit: 'hours' }, hard: { amount: '2', unit: 'days' }, ...awayBlank, level: 'merge' };
    expect(projectQuestionClockDiff(draft)).toEqual({ easyMinutes: null, hardMinutes: 2880, level: 'merge', ...noAway });
  });

  it('sends a level change alone where a wait is held', () => {
    const draft = opened(set);
    draft.questionWaits = { ...draft.questionWaits!, level: 'merge' };
    expect(projectQuestionClockDiff(draft)).toEqual({ easyMinutes: 60, hardMinutes: 1440, level: 'merge', ...noAway });
  });

  it('clears with all five null when every wait is blank', () => {
    const draft = opened(set);
    draft.questionWaits = { easy: { amount: '', unit: 'hours' }, hard: { amount: ' ', unit: 'days' }, ...awayBlank, level: 'merge' };
    expect(projectQuestionClockDiff(draft)).toEqual({ easyMinutes: null, hardMinutes: null, level: null, ...noAway });
  });

  it('clears a held away pair along with the rest when every wait is blank', () => {
    const draft = opened({ ...set, questionClockAwayEasyMinutes: 120 });
    draft.questionWaits = {
      easy: { amount: '', unit: 'hours' },
      hard: { amount: '', unit: 'days' },
      ...awayBlank,
      level: 'build',
    };
    expect(projectQuestionClockDiff(draft)).toEqual({ easyMinutes: null, hardMinutes: null, level: null, ...noAway });
  });

  it('sends nothing for a level change where every wait is blank and none was set', () => {
    const draft = opened();
    draft.questionWaits = { ...draft.questionWaits!, level: 'merge' };
    expect(projectQuestionClockDiff(draft)).toBeNull();
  });

  it('sends the away pair with the usual pair blank, and the level with it', () => {
    const draft = opened();
    draft.questionWaits = {
      ...draft.questionWaits!,
      awayEasy: { amount: '30', unit: 'minutes' },
      awayHard: { amount: '1', unit: 'days' },
    };
    expect(projectQuestionClockDiff(draft)).toEqual({
      easyMinutes: null,
      hardMinutes: null,
      level: 'build',
      awayEasyMinutes: 30,
      awayHardMinutes: 1440,
    });
  });

  it('keeps a saved away pair when only the usual pair changes', () => {
    const draft = opened({ ...set, questionClockAwayEasyMinutes: 120, questionClockAwayHardMinutes: 2880 });
    draft.questionWaits = { ...draft.questionWaits!, easy: { amount: '2', unit: 'hours' } };
    expect(projectQuestionClockDiff(draft)).toEqual({
      easyMinutes: 120,
      hardMinutes: 1440,
      level: 'build',
      awayEasyMinutes: 120,
      awayHardMinutes: 2880,
    });
  });

  it('sends text that is no wait as 0 and a long one past the cap, for the server to refuse', () => {
    const draft = opened();
    draft.questionWaits = { easy: { amount: 'soon', unit: 'hours' }, hard: { amount: '31', unit: 'days' }, ...awayBlank, level: 'build' };
    expect(projectQuestionClockDiff(draft)).toEqual({ easyMinutes: 0, hardMinutes: 43201, level: 'build', ...noAway });
  });
});
