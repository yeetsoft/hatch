import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { IssueFacts } from './IssueFacts';
import type { Issue, Project } from '../types';

const issue = (over: Partial<Issue> = {}): Issue => ({
  key: 'AER-1',
  projectId: 1,
  projectKey: 'AER',
  type: 'task',
  title: 'A task',
  description: '',
  specification: '',
  statusId: 1,
  rank: 0,
  parentKey: null,
  childKeys: [],
  dependsOnKeys: [],
  dependentKeys: [],
  readyAt: null,
  dueAt: null,
  pullRequestUrl: null,
  onePr: false,
  onePrOwn: null,
  onePrFrom: null,
  onePrEnforced: false,
  releaseNote: null,
  modelOverride: null,
  effortOverride: null,
  planningModel: null,
  planningEffort: null,
  planningPickBy: null,
  codingModel: null,
  codingEffort: null,
  codingPickBy: null,
  assignee: null,
  createdBy: 'Pam Beesly',
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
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
  stallResumeSeconds: 0,
  mergeChecks: [],
  wipLimit: null,
  descriptionWrittenBy: null,
  specificationWrittenBy: null,
  descriptionWrittenByKind: null,
  specificationWrittenByKind: null,
  ...over,
});

const project = (over: Partial<Project> = {}): Project => ({
  id: 1,
  key: 'AER',
  name: 'Aerial',
  issueCount: 1,
  lastIssueNumber: 1,
  createdAt: '2026-01-01T00:00:00Z',
  color: '#336699',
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

const render = (i: Issue, p: Project | null = project(), stopped = false) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <IssueFacts issue={i} project={p} stopped={stopped} />
    </MemoryRouter>,
  );

describe('IssueFacts', () => {
  it('says a ticket finished with no code, and why, only when it carries the declaration', () => {
    expect(render(issue({ noCode: 'The setting was already off.' }))).toContain(
      'Finished with no code: The setting was already off.',
    );
    expect(render(issue())).not.toContain('Finished with no code');
  });

  it('says a pull that is not honoured beside the parent, and nothing else where there is none', () => {
    const html = render(issue({ parentKey: 'OPS-1', pullPassedOver: 'OPS-1' }));
    expect(html).toContain('OPS-1 is in progress, but its pull is not honoured in AER');
    expect(render(issue({ parentKey: 'OPS-1' }))).not.toContain('pull is not honoured');
  });

  it('draws no Parent for an ambition, which takes none, and one for every other type', () => {
    expect(render(issue({ type: 'ambition' }))).not.toContain('Parent');
    expect(render(issue({ type: 'epic' }))).toContain('Parent');
  });

  it('says a masked pull as outside your scope', () => {
    expect(render(issue({ fromBeyondScope: ['pullPassedOver'] }))).toContain(
      'from an issue outside your scope, not honoured in AER',
    );
  });

  it('draws both picks for every type, each with who set it', () => {
    const html = render(
      issue({ type: 'task', planningModel: 'sonnet', planningEffort: 'medium', planningPickBy: 'Pipette' }),
    );
    expect(html).toContain('Planning pick');
    expect(html).toContain('sonnet, medium effort, set by Pipette');
    expect(html).toContain('Coding pick');
    expect(render(issue())).toMatch(/Coding pick<\/[^>]+>(<[^>]+>)*the playbook decides/);
  });

  it('draws every field it has, and holds nothing that can write', () => {
    const html = render(
      issue({
        type: 'epic',
        parentKey: 'AER-0',
        assignee: { kind: 'person', id: 'p-1', name: 'Pam Beesly' },
        priority: 'expedited',
        priorityOwn: 'normal',
        priorityFrom: 'AER-0',
        express: true,
        readyAt: '2026-01-05T00:00:00Z',
        dueAt: '2026-01-10T00:00:00Z',
        pullRequestUrl: 'https://example.com/pr/1',
        onePr: false,
        onePrOwn: null,
        onePrFrom: null,
        modelOverride: 'claude-opus-5',
        effortOverride: 'high',
        wipLimit: 3,
      }),
    );

    // §6.2 / §6.3: nothing in read mode can write.
    expect(html).not.toContain('<select');
    expect(html).not.toContain('<input');
    expect(html).not.toContain('<button');

    expect(html).not.toContain('Priority');
    expect(html).not.toContain('Pre-approval');
    expect(html).toContain('Pam Beesly (person)');
    expect(html).toContain('claude-opus-5');
    expect(html).toContain('high');
    expect(html).toContain('3');
    expect(html).toContain('AER-0');
  });

  it('reads every empty field as an em dash, and drops the WIP row on a non-epic', () => {
    const html = render(issue());

    expect(html).not.toContain('<select');
    expect(html).not.toContain('<input');
    expect(html).not.toContain('<button');

    expect(html).not.toContain('Priority');
    expect(html).not.toContain('Pre-approval');

    expect(html).toContain('—');
    expect(html).toContain('the playbook decides');
    expect(html).not.toContain('Stories at once');
    expect(html).not.toContain('Runner tags');
    expect(html).not.toContain('Dangerous');
    expect(html).not.toContain('Omitted runners');
  });

  it('labels the WIP field "Epics at once" for an ambition, and "Stories at once" for an epic', () => {
    expect(render(issue({ type: 'ambition', wipLimit: 2 }))).toContain('Epics at once');
    expect(render(issue({ type: 'epic', parentKey: 'AER-0', wipLimit: 2 }))).toContain('Stories at once');
  });

  it('labels the WIP field "Children at once" for a work ticket with children, and draws none without', () => {
    expect(render(issue({ type: 'work', childKeys: ['AER-2'], wipLimit: 2 }))).toContain('Children at once');
    expect(render(issue({ type: 'work', childBeyondScope: true, wipLimit: 2 }))).toContain('Children at once');
    expect(render(issue({ type: 'work', wipLimit: 2 }))).not.toContain('Children at once');
  });

  it('draws a Local model field at prefer, naming the ancestor it came from, and none at none', () => {
    const prefer = render(issue({ localModel: 'prefer', localModelFrom: 'AER-9' }));
    expect(prefer).toContain('Local model');
    expect(prefer).toContain('Prefer (inherited from AER-9)');
    expect(render(issue({ localModel: 'require' }))).toContain('Require');
    expect(render(issue())).not.toContain('Local model');
  });

  it('draws a Human work field at human, naming the ancestor it came from, and not at agent', () => {
    const human = render(issue({ humanWork: 'human', humanWorkFrom: 'AER-9' }));
    expect(human).toContain('Human work');
    expect(human).toContain('Human (inherited from AER-9)');
    expect(render(issue())).not.toContain('Human work');
  });

  it('draws a Human work field at local, naming the ancestor it came from, and just the word when own', () => {
    const inherited = render(issue({ humanWork: 'local', humanWorkFrom: 'AER-9' }));
    expect(inherited).toContain('Human work');
    expect(inherited).toContain('Local (inherited from AER-9)');
    const own = render(issue({ humanWork: 'local', humanWorkOwn: 'local' }));
    expect(own).toContain('Human work');
    expect(own).toContain('Local');
    expect(own).not.toContain('inherited from');
  });

  it('draws a Design field for a marked issue, and not for an unmarked one', () => {
    const waiting = render(issue({ design: true, designedAt: '2026-12-01T00:00:00Z', designDoneAt: null }));
    expect(waiting).toContain('Design');
    expect(waiting).toContain('Waiting for design');

    const done = render(
      issue({ design: true, designedAt: '2026-12-01T00:00:00Z', designDoneAt: '2026-12-05T00:00:00Z' }),
    );
    expect(done).toContain('Designed ');
    expect(done).not.toContain('Waiting for design');

    for (const unmarked of [render(issue({ design: false })), render(issue())]) {
      expect(unmarked).not.toContain('Waiting for design');
      expect(unmarked).not.toContain('Designed ');
    }
  });

  it('draws a Runner tags field with the union sentence when runnerTags is non-empty', () => {
    const html = render(issue({ runnerTags: ['linux'] }));

    expect(html).toContain('Runner tags');
    expect(html).toContain('Runners tagged linux.');
  });

  it('draws a Dangerous field with the reason when dangerous is set', () => {
    const html = render(issue({ dangerous: 'load-tests the API', dangerousFrom: null }));

    expect(html).toContain('Dangerous');
    expect(html).toContain('load-tests the API');
  });

  it('names the ancestor when the dangerous reason is inherited', () => {
    const html = render(issue({ dangerous: 'load-tests the API', dangerousFrom: 'HA-1' }));

    expect(html).toContain('Dangerous');
    expect(html).toContain('load-tests the API · inherited from HA-1');
  });

  it('draws an Omitted runners field with the reason for an own omission', () => {
    const html = render(
      issue({
        omittedRunners: [{ runner: 'ci-box', reason: 'flaky disk', by: 'Pam Beesly', at: '2026-01-01T00:00:00Z', fromKey: null }],
      }),
    );

    expect(html).toContain('Omitted runners');
    expect(html).toContain('ci-box');
    expect(html).toContain('flaky disk');
    expect(html).not.toContain('from ');
  });

  it('names the source ticket when an omission is inherited', () => {
    const html = render(
      issue({
        omittedRunners: [{ runner: 'ci-box', reason: null, by: 'ci-box', at: '2026-01-01T00:00:00Z', fromKey: 'AER-9' }],
      }),
    );

    expect(html).toContain('ci-box');
    expect(html).toContain('from AER-9');
  });
});
