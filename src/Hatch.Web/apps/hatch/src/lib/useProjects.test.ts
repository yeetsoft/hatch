import { describe, expect, it } from 'vitest';
import { hasMultipleProjects } from './useProjects';
import type { Project } from '../types';

const project = (over: Partial<Project>): Project => ({
  id: 1,
  key: 'AER',
  name: 'Aerial',
  issueCount: 0,
  lastIssueNumber: 0,
  createdAt: '2026-01-01T00:00:00Z',
  color: null,
  icon: null,
  logoUpdatedAt: null,
  repositories: [],
  members: [],
  canApprove: false,
  canAdminister: false,
  landing: 'pull-request',
  checksRequired: true,
  onePullRequest: false,
  autoHealBugEnabled: false,
  autoHealBugPriority: 'emergency',
  autoHealBugPreApproval: 'express',
  autoHealBugStatusId: null,
  autoHealBugModel: 'fable',
  autoHealBugEffort: 'max',
  repoSourced: false,
  repoSourcedBy: null,
  repoSourcedAt: null,
  bindsTracker: false,
  bindsTrackerBy: null,
  bindsTrackerAt: null,
  reflectionCadenceDays: null,
  reflectionLastPeriodStart: null,
  reflectionNextDueAt: null,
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
  filesSecondTryTickets: true,
  filesSecondTryTicketsBy: null,
  filesSecondTryTicketsAt: null,
  keysPickModels: false,
  keysPickModelsBy: null,
  keysPickModelsAt: null,
  onePullRequestPolicy: 'optional',
  onePullRequestPolicyBy: null,
  onePullRequestPolicyAt: null,
  priority: 'normal',
  priorityBy: null,
  priorityAt: null,
  ...over,
});

describe('hasMultipleProjects', () => {
  it('is false for no projects', () => {
    expect(hasMultipleProjects([])).toBe(false);
  });

  it('is false for a single project', () => {
    expect(hasMultipleProjects([project({ id: 1, key: 'AER' })])).toBe(false);
  });

  it('is true for two or more projects', () => {
    expect(hasMultipleProjects([project({ id: 1, key: 'AER' }), project({ id: 2, key: 'HA' })])).toBe(true);
  });
});
