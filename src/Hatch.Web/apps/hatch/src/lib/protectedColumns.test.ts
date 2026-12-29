import { describe, expect, it } from 'vitest';
import { bulkApprovalBlocked, bulkBlocked, columnBlocked, confirmMove, hasMergeColumn, moveBlocked } from './protectedColumns';
import { PERMISSION_TITLE } from './preApproval';
import type { ContributionRecord, IssueCard, Project, Status } from '../types';

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status => ({
  id,
  name: `status-${id}`,
  sortOrder,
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
  color: '#6b7280',
  ...opts,
});

const PROTECTED_MERGING = status(1, 0, { isProtected: true, mergesPullRequest: true });
const PROTECTED_ONLY = status(2, 1, { isProtected: true });
const PLAIN = status(3, 2);

describe('moveBlocked', () => {
  it('allows an approver with a pull request into a protected-and-merging column', () => {
    expect(moveBlocked(PROTECTED_MERGING, { canApprove: true }, { pullRequestUrl: 'https://example.com/pr/1' })).toBeNull();
  });

  it('blocks an approver with no pull request, naming the missing pull request', () => {
    expect(moveBlocked(PROTECTED_MERGING, { canApprove: true }, { pullRequestUrl: null })).toMatch(/pull request/i);
  });

  it('blocks a non-approver moving into a protected column, naming the approval requirement', () => {
    expect(moveBlocked(PROTECTED_ONLY, { canApprove: false }, { pullRequestUrl: null })).toMatch(/approver/i);
    expect(moveBlocked(PROTECTED_MERGING, { canApprove: false }, { pullRequestUrl: 'https://example.com/pr/1' })).toMatch(
      /approver/i,
    );
  });

  it('allows anyone into an unprotected, non-merging column', () => {
    expect(moveBlocked(PLAIN, { canApprove: false }, { pullRequestUrl: null })).toBeNull();
    expect(moveBlocked(PLAIN, { canApprove: true }, { pullRequestUrl: 'https://example.com/pr/1' })).toBeNull();
  });

  it('blocks against a protected column the same way a non-approver is blocked, when project is missing', () => {
    expect(moveBlocked(PROTECTED_ONLY, null, { pullRequestUrl: null })).toMatch(/approver/i);
    expect(moveBlocked(PROTECTED_ONLY, undefined, { pullRequestUrl: null })).toMatch(/approver/i);
  });
});

const project = (over: Partial<Project> = {}): Project => ({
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

const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'AER-1',
  projectKey: 'AER',
  type: 'task',
  title: 'AER-1',
  statusId: 1,
  rank: 0,
  parentKey: null,
  readyAt: null,
  dueAt: null,
  openQuestions: 0,
  assignee: null,
  claim: null,
  expedited: false,
  priority: 'normal',
  priorityOwn: 'normal',
  priorityFrom: null,
  preApproval: 'none',
  preApprovalOwn: 'none',
  preApprovalFrom: null,
  localModel: 'none',
  localModelOwn: 'none',
  localModelFrom: null,
  humanWork: 'agent',
  humanWorkOwn: 'inherit',
  humanWorkFrom: null,
  runnerTags: [],
  runnerTagsOwn: [],
  runnerTagsFrom: [],
  dangerousOwn: null,
  dangerous: null,
  dangerousFrom: null,
  omittedRunnersOwn: [],
  omittedRunners: [],
  express: false,
  stalledAt: null,
  stalledWhy: null,
  held: false,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  createdBy: 'Britta Perry',
  projectPriority: 'normal',
  ...over,
});

describe('columnBlocked', () => {
  it('is null for every status when nothing is being dragged', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: false })]]);
    expect(columnBlocked(PROTECTED_ONLY, null, projectsByKey)).toBeNull();
    expect(columnBlocked(PROTECTED_MERGING, null, projectsByKey)).toBeNull();
    expect(columnBlocked(PLAIN, null, projectsByKey)).toBeNull();
  });

  it('allows an approver with a pull request onto a protected-and-merging column', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: true })]]);
    const dragging = card({ pullRequestUrl: 'https://example.com/pr/1' });
    expect(columnBlocked(PROTECTED_MERGING, dragging, projectsByKey)).toBeNull();
  });

  it('blocks a non-approver with the approval reason', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: false })]]);
    expect(columnBlocked(PROTECTED_ONLY, card(), projectsByKey)).toMatch(/approver/i);
  });

  it('blocks a card with no pull request onto a merge-only column with the merge reason', () => {
    const mergeOnly = status(4, 3, { mergesPullRequest: true });
    const projectsByKey = new Map([['AER', project({ canApprove: true })]]);
    expect(columnBlocked(mergeOnly, card({ pullRequestUrl: null }), projectsByKey)).toMatch(/pull request/i);
  });

  it('is unblocked onto a plain column regardless of approval', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: false })]]);
    expect(columnBlocked(PLAIN, card(), projectsByKey)).toBeNull();
  });

  it('blocks a dragging card whose project is absent from the map, the same as a non-approver', () => {
    const projectsByKey = new Map<string, Project>();
    expect(columnBlocked(PROTECTED_ONLY, card(), projectsByKey)).toMatch(/approver/i);
  });
});

describe('bulkBlocked', () => {
  it('is null for every status when there is nothing to check', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: false })]]);
    expect(bulkBlocked(PROTECTED_ONLY, [], projectsByKey)).toBeNull();
    expect(bulkBlocked(PROTECTED_MERGING, [], projectsByKey)).toBeNull();
    expect(bulkBlocked(PLAIN, [], projectsByKey)).toBeNull();
  });

  it('blocks on a protected column when one result among others cannot approve, naming that result first', () => {
    const projectsByKey = new Map([
      ['AER', project({ key: 'AER', canApprove: true })],
      ['HA', project({ key: 'HA', canApprove: false })],
    ]);
    const issues = [
      card({ key: 'AER-1', projectKey: 'AER', statusId: 99, pullRequestUrl: 'https://example.com/pr/1' }),
      card({ key: 'HA-1', projectKey: 'HA', statusId: 99, pullRequestUrl: 'https://example.com/pr/2' }),
    ];
    expect(bulkBlocked(PROTECTED_ONLY, issues, projectsByKey)).toMatch(/^HA-1:.*approver/i);
    expect(bulkBlocked(PROTECTED_MERGING, issues, projectsByKey)).toMatch(/^HA-1:.*approver/i);
  });

  it('blocks on a merge-only column when one result among others has no pull request', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: true })]]);
    const mergeOnly = status(4, 3, { mergesPullRequest: true });
    const issues = [
      card({ key: 'AER-1', statusId: 99, pullRequestUrl: 'https://example.com/pr/1' }),
      card({ key: 'AER-2', statusId: 99, pullRequestUrl: null }),
    ];
    expect(bulkBlocked(mergeOnly, issues, projectsByKey)).toMatch(/^AER-2:.*pull request/i);
  });

  it('stays unblocked when every result passes both gates', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: true })]]);
    const issues = [
      card({ key: 'AER-1', statusId: 99, pullRequestUrl: 'https://example.com/pr/1' }),
      card({ key: 'AER-2', statusId: 99, pullRequestUrl: 'https://example.com/pr/2' }),
    ];
    expect(bulkBlocked(PLAIN, issues, projectsByKey)).toBeNull();
    expect(bulkBlocked(PROTECTED_MERGING, issues, projectsByKey)).toBeNull();
  });

  it('does not count a result already standing in the target column against that column, only against others', () => {
    const projectsByKey = new Map([['AER', project({ canApprove: false })]]);
    const already = card({ key: 'AER-1', statusId: PROTECTED_ONLY.id, pullRequestUrl: null });
    expect(bulkBlocked(PROTECTED_ONLY, [already], projectsByKey)).toBeNull();
    expect(bulkBlocked(PROTECTED_MERGING, [already], projectsByKey)).toMatch(/approver/i);
  });

  it('blocks on a protected column when a result project is absent from the map, the same as a non-approver', () => {
    const projectsByKey = new Map<string, Project>();
    expect(bulkBlocked(PROTECTED_ONLY, [card({ statusId: 99 })], projectsByKey)).toMatch(/approver/i);
  });
});

describe('bulkApprovalBlocked', () => {
  const approver = new Map([['AER', project({ key: 'AER', canApprove: true })]]);
  const nonApprover = new Map([['AER', project({ key: 'AER', canApprove: false })]]);

  it('is null for an empty selection', () => {
    expect(bulkApprovalBlocked('preapproved', [], nonApprover)).toBeNull();
  });

  it('blocks nothing for an approver, whatever the issues hold', () => {
    const issues = [card({ preApprovalOwn: 'none' }), card({ key: 'AER-2', preApprovalOwn: 'preapproved' })];
    for (const level of ['inherit', 'none', 'express', 'preapproved'] as const) {
      expect(bulkApprovalBlocked(level, issues, approver)).toBeNull();
    }
  });

  it('blocks a non-approver on Pre-approved, naming the issue and the reason', () => {
    expect(bulkApprovalBlocked('preapproved', [card({ preApprovalOwn: 'none' })], nonApprover)).toBe(
      `AER-1: ${PERMISSION_TITLE}`,
    );
  });

  it('lets a non-approver set the other levels on issues that are not pre-approved', () => {
    const issues = [card({ preApprovalOwn: 'none' }), card({ key: 'AER-2', preApprovalOwn: 'express' })];
    for (const level of ['inherit', 'none', 'express'] as const) {
      expect(bulkApprovalBlocked(level, issues, nonApprover)).toBeNull();
    }
  });

  it('blocks a non-approver on any other level for an issue that is itself pre-approved', () => {
    const issues = [card({ preApprovalOwn: 'preapproved' })];
    for (const level of ['inherit', 'none', 'express'] as const) {
      expect(bulkApprovalBlocked(level, issues, nonApprover)).toMatch(/^AER-1:/);
    }
  });

  it('skips an issue already at the level', () => {
    expect(bulkApprovalBlocked('preapproved', [card({ preApprovalOwn: 'preapproved' })], nonApprover)).toBeNull();
  });

  it('names the first blocked issue', () => {
    const issues = [
      card({ key: 'AER-1', preApprovalOwn: 'preapproved' }),
      card({ key: 'AER-2', preApprovalOwn: 'none' }),
      card({ key: 'AER-3', preApprovalOwn: 'none' }),
    ];
    expect(bulkApprovalBlocked('preapproved', issues, nonApprover)).toMatch(/^AER-2:/);
  });

  it('asks the project the issues move into, when they move', () => {
    const issues = [card({ preApprovalOwn: 'none' })];
    expect(bulkApprovalBlocked('preapproved', issues, nonApprover, { canApprove: true })).toBeNull();
    expect(bulkApprovalBlocked('preapproved', issues, approver, { canApprove: false })).toMatch(/^AER-1:/);
  });

  it('fails closed for a project it does not know', () => {
    expect(bulkApprovalBlocked('preapproved', [card({ preApprovalOwn: 'none' })], new Map())).toMatch(/^AER-1:/);
  });
});

describe('hasMergeColumn', () => {
  it('is false with no columns', () => {
    expect(hasMergeColumn([])).toBe(false);
  });

  it('is false when a column is protected but does not merge the pull request', () => {
    expect(hasMergeColumn([PROTECTED_ONLY])).toBe(false);
  });

  it('is false when a column merges the pull request but is not protected', () => {
    const mergeOnly = status(4, 3, { mergesPullRequest: true });
    expect(hasMergeColumn([mergeOnly])).toBe(false);
  });

  it('is true when one column is both protected and merges the pull request', () => {
    expect(hasMergeColumn([PROTECTED_ONLY, PROTECTED_MERGING])).toBe(true);
  });
});

describe('confirmMove', () => {
  const record = (over: Partial<ContributionRecord> = {}): ContributionRecord => ({
    pullRequestUrl: null,
    headBranch: null,
    authorLogin: 'someone',
    authorAssociation: 'NONE',
    filedAt: '2026-11-11T00:00:00Z',
    filedBy: 'runner',
    ...over,
  });
  const MERGING = status(4, 3, { mergesPullRequest: true });
  const issue = { key: 'HA-9', statusId: 3, contribution: record() };

  it('says nothing for an issue that is not a contribution', () => {
    expect(confirmMove(MERGING, { ...issue, contribution: null })).toBeNull();
    expect(confirmMove(MERGING, { key: 'HA-9', statusId: 3 })).toBeNull();
  });

  it('says nothing for a contribution moving into a column that does not merge', () => {
    expect(confirmMove(PLAIN, { ...issue, statusId: 9 })).toBeNull();
    expect(confirmMove(PROTECTED_ONLY, issue)).toBeNull();
  });

  it('says nothing for a drop that stays in its own column', () => {
    expect(confirmMove(MERGING, { ...issue, statusId: MERGING.id })).toBeNull();
  });

  it('names the origin and the merge for a contribution into a merging column', () => {
    const sentence = confirmMove(
      MERGING,
      { ...issue, contribution: record({ originKey: 'AER-12', originInstance: 'https://hatch.example.org' }) },
    );
    expect(sentence).toContain('HA-9');
    expect(sentence).toContain('AER-12 · hatch.example.org');
    expect(sentence).toMatch(/merges someone else's branch/);
  });

  it('names the author when the record has no origin', () => {
    expect(confirmMove(MERGING, issue)).toContain('@someone');
  });

  it('leaves the refusal to moveBlocked', () => {
    expect(moveBlocked(MERGING, { canApprove: false }, { pullRequestUrl: null })).toMatch(/pull request/i);
  });
});
