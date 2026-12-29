import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ProjectRow } from './ProjectRow';
import type { Project } from '../types';

const BASE: Project = {
  id: 1,
  key: 'AER',
  name: 'Aerospace',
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
};

const noop = () => undefined;

describe('ProjectRow', () => {
  it('renders the key inside <code>', () => {
    const html = renderToStaticMarkup(<ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    expect(html).toContain('<code>AER</code>');
  });

  it("draws the project's mark", () => {
    const html = renderToStaticMarkup(<ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    expect(html).toContain('role="img"');
    expect(html).toContain(`aria-label="${BASE.name}"`);
  });

  it('shows the repository count and the primary\'s canonical, muted, when there are repositories', () => {
    const project: Project = {
      ...BASE,
      repositories: [
        { remote: 'git@github.com:yeetsoft/aer.git', canonical: 'github.com/yeetsoft/aer', baseBranch: null, changelog: false },
        { remote: 'git@github.com:yeetsoft/aer2.git', canonical: 'github.com/yeetsoft/aer2', baseBranch: null, changelog: false },
      ],
    };
    const html = renderToStaticMarkup(<ProjectRow project={project} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    expect(html).toContain('2');
    expect(html).toContain('class="text-muted">github.com/yeetsoft/aer<');
  });

  it('shows no muted canonical when there are no repositories', () => {
    const html = renderToStaticMarkup(<ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    // The decisions cell's own "No limit" is muted too, so look for the canonical's span only.
    expect(html).not.toMatch(/class="text-muted">github\.com/);
    expect(html).not.toMatch(/<td>0 <span/);
  });

  it('disables Delete when the project has issues, and not otherwise', () => {
    const withIssues: Project = { ...BASE, issueCount: 3 };
    const busy = renderToStaticMarkup(<ProjectRow project={withIssues} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    const deleteButton = /<button[^>]*>Delete<\/button>/.exec(busy)![0];
    expect(deleteButton).toContain('disabled=""');

    const idle = renderToStaticMarkup(<ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    const idleDelete = /<button[^>]*>Delete<\/button>/.exec(idle)![0];
    expect(idleDelete).not.toContain('disabled=""');
  });

  it('shows no Claim button when the project has an owner', () => {
    const project: Project = { ...BASE, members: [{ personId: '1', name: 'A', role: 'owner' }] };
    const html = renderToStaticMarkup(<ProjectRow project={project} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    expect(html).not.toContain('>Claim<');
  });

  it('shows a Claim button when the project has no owner', () => {
    const html = renderToStaticMarkup(<ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);
    expect(html).toContain('>Claim<');
  });

  it('shows how many known failures the project holds, on a button that opens them', () => {
    const html = renderToStaticMarkup(
      <ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={3} onFailures={noop} />,
    );
    expect(html).toMatch(/<button[^>]*aria-label="Known failures: 3"[^>]*>3<\/button>/);
  });

  it('shows a dash while the count is pending or its read failed', () => {
    const html = renderToStaticMarkup(
      <ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />,
    );
    expect(html).toMatch(/<button[^>]*aria-label="Known failures"[^>]*>—<\/button>/);
  });

  it('shows a zero as a zero', () => {
    const html = renderToStaticMarkup(
      <ProjectRow project={BASE} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={0} onFailures={noop} />,
    );
    expect(html).toMatch(/aria-label="Known failures: 0"[^>]*>0<\/button>/);
  });

  const row = (project: Project) =>
    renderToStaticMarkup(<ProjectRow project={project} onEdit={noop} onDelete={noop} onClaim={noop} failureCount={null} onFailures={noop} />);

  it('says No limit, muted, where the project has no decisions limit', () => {
    expect(row(BASE)).toContain('<span class="text-muted">No limit</span>');
  });

  it('reads the number owed of the limit, and who set it', () => {
    const html = row({
      ...BASE,
      decisionsLimit: 6,
      decisionsOwed: 4,
      decisionsLimitBy: 'Dana',
      decisionsLimitAt: '2026-03-09T00:00:00Z',
    });

    expect(html).toContain('Decisions: 4 of 6 owed');
    expect(html).toContain(`<div class="text-muted">set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}</div>`);
    expect(html).not.toContain('No limit');
  });

  it('leaves out the set-by line when the limit was never written', () => {
    const html = row({ ...BASE, decisionsLimit: 6, decisionsOwed: 0 });

    expect(html).toContain('Decisions: 0 of 6 owed');
    expect(html).not.toContain('set by');
  });

  it('reads just the limit where an older server sends no count owed', () => {
    const html = row({ ...BASE, decisionsLimit: 6 });

    expect(html).toContain('Decisions limit: 6');
    expect(html).not.toContain('owed');
  });
});
