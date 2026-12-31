import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ProjectEditDialog } from './ProjectEditDialog';
import { savedThenClose } from '../lib/savedThenClose';
import type { Project } from '../types';

// canAdminister: false so the read-only summary paragraph renders - the
// editable branch isn't what's being proven here. The three new useLoaded
// calls (getPeople, getAssignees, getStatuses) fire inside useEffect, which
// renderToStaticMarkup never runs, so nothing calls fetch during this test -
// the same reason TrunkBuildBugDialog.test.tsx's "before the column fetch
// resolves" test works with no network stub.
function project(overrides: Partial<Project>): Project {
  return {
    id: 1,
    key: 'AER',
    name: 'Aerial',
    issueCount: 0,
    lastIssueNumber: 0,
    createdAt: '2026-01-01',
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
    runnerTags: [],
    ...overrides,
  };
}

function render(p: Project) {
  return renderToStaticMarkup(
    <MemoryRouter>
      <ProjectEditDialog project={p} onClose={() => undefined} onSaved={() => undefined} />
    </MemoryRouter>,
  );
}

describe('ProjectEditDialog', () => {
  it('summarizes auto-heal as off when the switch is off', () => {
    const html = render(project({ autoHealBugEnabled: false }));

    expect(html).toContain('auto-heal off,');
  });

  it('summarizes auto-heal with its priority, pre-approval and column when the switch is on', () => {
    const html = render(
      project({
        autoHealBugEnabled: true,
        autoHealBugPriority: 'emergency',
        autoHealBugPreApproval: 'express',
        autoHealBugStatusId: null,
        autoHealBugModel: 'fable',
        autoHealBugEffort: 'max',
      }),
    );

    expect(html).toContain('files a emergency bug at express pre-approval in the automatic column,');
  });

  it('says which model and effort the filed bug runs on', () => {
    const html = render(
      project({ autoHealBugEnabled: true, autoHealBugModel: 'opus', autoHealBugEffort: 'high' }),
    );

    expect(html).toContain('in the automatic column, running opus at high effort,');
  });

  it('gives an owner a model and an effort choice beside the other trunk-failure settings, on the project\'s own values', () => {
    const html = render(
      project({ canAdminister: true, autoHealBugEnabled: true, autoHealBugModel: 'opus', autoHealBugEffort: 'high' }),
    );

    const fieldset = html.slice(html.indexOf('File a bug when the trunk fails'));
    expect(fieldset).toContain('>Model<');
    expect(fieldset).toContain('>Effort<');
    expect(fieldset).toMatch(/<option value="opus" selected="">opus<\/option>/);
    expect(fieldset).toMatch(/<option value="high" selected="">high<\/option>/);
    expect(fieldset.indexOf('>Model<')).toBeLessThan(fieldset.indexOf('>Column<'));
  });

  // The dependency-files load is a useEffect renderToStaticMarkup never runs, so
  // only this "nothing loaded yet" state is reachable here; parsed, invalid and
  // ambiguous are proven by lib/dependencyFiles.test.ts.
  it('says no runner has read the declaration beside a bound repository', () => {
    const html = render(
      project({
        canAdminister: true,
        repositories: [{ remote: 'git@forge.example:owner/repo.git', canonical: 'forge.example/owner/repo', baseBranch: null, changelog: false }],
      }),
    );

    expect(html).toContain('no runner has read its declaration yet');
  });

  it('hints each reorder arrow in the words its label carries', () => {
    const remote = 'git@forge.example:owner/repo.git';
    const html = render(
      project({ canAdminister: true, repositories: [{ remote, canonical: 'forge.example/owner/repo', baseBranch: null, changelog: false }] }),
    );

    for (const way of ['up', 'down']) {
      expect(html).toContain(`aria-label="Move ${remote} ${way}"`);
      expect(html).toContain(`title="Move ${remote} ${way}"`);
    }
  });

  describe('a repository electing a changelog', () => {
    const repositories = [
      { remote: 'git@forge.example:owner/one.git', canonical: 'forge.example/owner/one', baseBranch: null, changelog: true },
      { remote: 'git@forge.example:owner/two.git', canonical: 'forge.example/owner/two', baseBranch: null, changelog: false },
    ];

    it('gives an owner a box per remote, ticked on the elected one alone', () => {
      const html = render(project({ canAdminister: true, repositories }));

      expect(html.match(/Writes a changelog/g)).toHaveLength(2);
      expect(html.match(/<input type="checkbox"[^>]*checked=""[^>]*\/>Writes a changelog/g)).toHaveLength(1);
      expect(html).not.toContain('>writes a changelog<');
    });

    it('tells a person who is not an owner which remote writes one, with no box', () => {
      const html = render(project({ canAdminister: false, repositories }));

      expect(html.match(/>writes a changelog</g)).toHaveLength(1);
      expect(html).not.toContain('Writes a changelog');
    });

    // The changelog-files load is a useEffect renderToStaticMarkup never runs, so
    // only the "nothing stored yet" state is reachable here; the four sentences
    // are proven by lib/changelogFiles.test.ts.
    it('says no runner has read its changelog yet beside the elected remote alone', () => {
      const html = render(project({ canAdminister: true, repositories }));

      expect(html.match(/no runner has read its changelog yet/g)).toHaveLength(1);
      expect(html).toMatch(/Writes a changelog<\/label><span class="text-muted">no runner has read its changelog yet/);
    });

    it('says it to a person who is not an owner too', () => {
      const html = render(project({ canAdminister: false, repositories }));

      expect(html.match(/no runner has read its changelog yet/g)).toHaveLength(1);
    });

    it('says nothing about a changelog beside a remote that does not elect one', () => {
      const html = render(
        project({ canAdminister: true, repositories: repositories.map((r) => ({ ...r, changelog: false })) }),
      );

      expect(html).not.toContain('no runner has read its changelog yet');
    });

    it('says nothing to a person who is not an owner where no remote is elected', () => {
      const html = render(
        project({ canAdminister: false, repositories: repositories.map((r) => ({ ...r, changelog: false })) }),
      );

      expect(html).not.toMatch(/writes a changelog/i);
    });
  });

  it('says nothing about a declaration where the project binds no repository', () => {
    const html = render(project({ canAdminister: true, repositories: [] }));

    expect(html).not.toContain('no runner has read its declaration yet');
  });

  it('summarizes playbooks as written on the board when repoSourced is off', () => {
    const html = render(project({ repoSourced: false }));

    expect(html).toContain('playbooks written on the board,');
  });

  it('summarizes playbooks as sourced from the repository when repoSourced is on', () => {
    const html = render(project({ repoSourced: true }));

    expect(html).toContain('playbooks sourced from the repository,');
  });

  it('summarizes runner tags as "Any runner." when the list is empty', () => {
    const html = render(project({ runnerTags: [] }));

    expect(html).toContain('Any runner.');
  });

  it('summarizes runner tags as "Runners tagged X and Y." when the list is not empty', () => {
    const html = render(project({ runnerTags: ['macos', 'xcode'] }));

    expect(html).toContain('Runners tagged macos and xcode.');
  });

  it('shows an owner the binds-tracker checkbox, disabled while the project binds no repository', () => {
    const html = render(project({ canAdminister: true, repositories: [] }));

    expect(html).toContain("This project binds the tracker&#x27;s own repository");
    expect(html).toMatch(/<input type="checkbox" disabled=""[^>]*\/>This project binds the tracker/);
  });

  it('shows an owner who set the flag, and when', () => {
    const html = render(
      project({ canAdminister: true, bindsTracker: true, bindsTrackerBy: 'Nathan', bindsTrackerAt: '2026-03-09T00:00:00Z' }),
    );

    expect(html).toContain(`set by Nathan on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows anyone else a sentence, and no control, where the project binds the tracker', () => {
    const html = render(
      project({ canAdminister: false, bindsTracker: true, bindsTrackerBy: 'Nathan', bindsTrackerAt: '2026-03-09T00:00:00Z' }),
    );

    expect(html).toContain('Binds the tracker&#x27;s own repository');
    expect(html).toContain('set by Nathan');
    expect(html).not.toContain('This project binds the tracker');
  });

  it('shows anyone else nothing about the tracker where the project does not bind it', () => {
    const html = render(project({ canAdminister: false, bindsTracker: false }));

    expect(html).not.toContain('Binds the tracker');
  });

  it('shows an owner both one-pull-request policy radios and the hint, optional checked for an optional project', () => {
    const html = render(project({ canAdminister: true, onePullRequestPolicy: 'optional' }));

    expect(html).toContain('Stories may set their own, either way');
    expect(html).toContain('Every story follows the project');
    expect(html).toContain('no story or bug may be given a setting of its own');
    expect(html).toMatch(/<input type="radio"[^>]*checked=""[^>]*\/>Stories may set their own, either way/);
  });

  it('shows an owner enforced checked for an enforced project', () => {
    const html = render(project({ canAdminister: true, onePullRequestPolicy: 'enforced' }));

    expect(html).toMatch(/<input type="radio"[^>]*checked=""[^>]*\/>Every story follows the project/);
  });

  it('shows an owner who set the one-pull-request policy, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        onePullRequestPolicyBy: 'Dana',
        onePullRequestPolicyAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner no set-by line when the one-pull-request policy has never been written', () => {
    const html = render(project({ canAdminister: true, onePullRequestPolicyBy: null, onePullRequestPolicyAt: null }));

    expect(html).not.toContain('set by');
  });

  it('shows anyone else the one-pull-request policy worked into the summary sentence, and no radios', () => {
    const optional = render(project({ canAdminister: false, onePullRequest: true, onePullRequestPolicy: 'optional' }));
    expect(optional).toContain('one pull request per story, which a story may override');

    const enforced = render(project({ canAdminister: false, onePullRequest: false, onePullRequestPolicy: 'enforced' }));
    expect(enforced).toContain('one pull request per task, which every story follows');

    expect(optional).not.toContain('Stories may set their own, either way');
    expect(optional).not.toContain('Every story follows the project');
  });

  it('shows anyone else the one-pull-request policy audit sentence when set', () => {
    const html = render(
      project({
        canAdminister: false,
        onePullRequestPolicyBy: 'Dana',
        onePullRequestPolicyAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(
      `The one-pull-request policy was set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}.`,
    );
  });

  it('shows an owner the check-approves-merge checkbox and its hint', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('A passing check approves the merge');
    expect(html).toContain("A check playbook&#x27;s pass out of the review column");
  });

  it('shows an owner who set the check-approves-merge flag, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        checkApprovesMerge: true,
        checkApprovesMergeBy: 'Nathan',
        checkApprovesMergeAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Nathan on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner no set-by line when the check-approves-merge flag has never been written', () => {
    const html = render(project({ canAdminister: true, checkApprovesMergeBy: null, checkApprovesMergeAt: null }));

    expect(html).not.toContain('set by');
  });

  it('shows anyone else a sentence, and no control, where a passing check approves the merge', () => {
    const html = render(project({ canAdminister: false, checkApprovesMerge: true }));

    expect(html).toContain('A passing check approves the merge');
    expect(html).not.toContain("A check playbook&#x27;s pass out of the review column");
  });

  it('shows anyone else a sentence where a passing check does not approve the merge', () => {
    const html = render(project({ canAdminister: false, checkApprovesMerge: false }));

    expect(html).toContain('A passing check does not approve the merge');
  });

  it('shows an owner of a pull-request project the bring-current-before-merging checkbox, on by default', () => {
    const html = render(project({ canAdminister: true, landing: 'pull-request' }));

    expect(html).toContain('Bring a branch current with the trunk before merging it');
    expect(html).toMatch(/<input type="checkbox" checked=""\/>Bring a branch current/);
  });

  it('shows an owner of a trunk-landing project no bring-current checkbox, since nothing merges there', () => {
    const html = render(project({ canAdminister: true, landing: 'trunk' }));

    expect(html).not.toContain('Bring a branch current with the trunk before merging it');
  });

  it('tells anyone else when a project merges branches without bringing them current', () => {
    const html = render(project({ canAdminister: false, landing: 'pull-request', updateBeforeMerge: false }));

    expect(html).toContain('branches merged without being brought current');
  });

  it('tells anyone else a project with no updateBeforeMerge brings branches current', () => {
    const html = render(project({ canAdminister: false, landing: 'pull-request' }));

    expect(html).toContain('branches brought current before merging');
  });

  it('shows an owner the no-code-closes checkbox and its hint', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('A no-code declaration closes the ticket');
    expect(html).toContain('A ticket that declared it finished with no code is carried');
  });

  it('shows an owner who set the no-code-closes flag, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        noCodeCloses: true,
        noCodeClosesBy: 'Dana',
        noCodeClosesAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner no set-by line when the no-code-closes flag has never been written', () => {
    const html = render(project({ canAdminister: true, noCodeClosesBy: null, noCodeClosesAt: null }));

    expect(html).not.toContain('set by');
  });

  it('shows anyone else a sentence, and no control, where a no-code declaration closes the ticket', () => {
    const html = render(project({ canAdminister: false, noCodeCloses: true }));

    expect(html).toContain('A no-code declaration closes the ticket');
    expect(html).not.toContain('A ticket that declared it finished with no code is carried');
  });

  it('shows anyone else a sentence where a no-code declaration does not close the ticket', () => {
    const html = render(project({ canAdminister: false, noCodeCloses: false }));

    expect(html).toContain('A no-code declaration does not close the ticket');
    expect(html).not.toContain('A ticket that declared it finished with no code is carried');
  });

  it('shows an owner the runners-work-contributions checkbox and its hint', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('Runners work contributions');
    expect(html).toContain('Lets runners resolve conflicts and fix failing builds on a contribution');
  });

  it('shows an owner who set the runners-work-contributions flag, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        runnersWorkContributions: true,
        runnersWorkContributionsBy: 'Dana',
        runnersWorkContributionsAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner no set-by line when the runners-work-contributions flag has never been written', () => {
    const html = render(
      project({ canAdminister: true, runnersWorkContributionsBy: null, runnersWorkContributionsAt: null }),
    );

    expect(html).not.toContain('set by');
  });

  it('shows anyone else a sentence, and no control, where runners work contributions', () => {
    const html = render(project({ canAdminister: false, runnersWorkContributions: true }));

    expect(html).toContain('Runners work contributions');
    expect(html).not.toContain('Lets runners resolve conflicts and fix failing builds');
  });

  it('shows anyone else a sentence where runners do not work contributions', () => {
    const html = render(project({ canAdminister: false, runnersWorkContributions: false }));

    expect(html).toContain('Runners do not work contributions');
    expect(html).not.toContain('Lets runners resolve conflicts and fix failing builds');
  });

  it('shows an owner the files-contributions checkbox and its hint', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('Files contributions');
    expect(html).toContain('outside pull requests as contributions on the board');
  });

  it('shows an owner who set the files-contributions flag, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        filesContributions: true,
        filesContributionsBy: 'Dana',
        filesContributionsAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner no set-by line when the files-contributions flag has never been written', () => {
    const html = render(
      project({ canAdminister: true, filesContributionsBy: null, filesContributionsAt: null }),
    );

    expect(html).not.toContain('set by');
  });

  it('shows anyone else a sentence, and no control, where contributions are filed', () => {
    const html = render(project({ canAdminister: false, filesContributions: true }));

    expect(html).toContain('Files contributions');
    expect(html).not.toContain('outside pull requests as contributions on the board');
  });

  it('shows anyone else a sentence where contributions are not filed', () => {
    const html = render(project({ canAdminister: false, filesContributions: false }));

    expect(html).toContain('Does not file contributions');
    expect(html).not.toContain('outside pull requests as contributions on the board');
  });

  it('shows an owner the unsigned-commits checkbox, ticked, and its hint', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('Allow unsigned commits');
    expect(html).toMatch(/<input[^>]*type="checkbox"[^>]*checked=""[^>]*\/>Allow unsigned commits/);
    expect(html).toContain('Off, only runners that sign their commits will work this project.');
  });

  it('shows an owner who changed the unsigned-commits setting, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        allowsUnsignedCommits: false,
        allowsUnsignedCommitsBy: 'Dana',
        allowsUnsignedCommitsAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner no set-by line when the unsigned-commits setting has never been written', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).not.toContain('set by');
  });

  it('shows anyone else a sentence, and no control, where only signed commits are allowed', () => {
    const html = render(
      project({
        canAdminister: false,
        allowsUnsignedCommits: false,
        allowsUnsignedCommitsBy: 'Dana',
        allowsUnsignedCommitsAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(
      `Allows only signed commits, set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}.`,
    );
    expect(html).not.toContain('Allow unsigned commits');
    expect(html).not.toContain('only runners that sign their commits');
  });

  it('shows anyone else nothing about it where unsigned commits are allowed', () => {
    const html = render(project({ canAdminister: false, allowsUnsignedCommits: true }));

    expect(html).not.toContain('signed commits');
    expect(html).not.toContain('Allow unsigned commits');
  });

  it('shows an owner the second-try checkbox, ticked, and its hint', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toMatch(
      /<input[^>]*type="checkbox"[^>]*checked=""[^>]*\/>File a bug for a test that keeps needing a second try/,
    );
    expect(html).toContain('Off, second tries are not recorded.');
  });

  it('shows an owner who changed the second-try setting, and when', () => {
    const html = render(
      project({
        canAdminister: true,
        filesSecondTryTickets: false,
        filesSecondTryTicketsBy: 'Dana',
        filesSecondTryTicketsAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows anyone else a sentence, and no control, where no bugs are filed for second tries', () => {
    const html = render(
      project({
        canAdminister: false,
        filesSecondTryTickets: false,
        filesSecondTryTicketsBy: 'Dana',
        filesSecondTryTicketsAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toContain(
      `Files no bugs for tests that need a second try, set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}.`,
    );
    expect(html).not.toContain('File a bug for a test');
  });

  it('shows anyone else nothing about it where bugs are filed for second tries', () => {
    const html = render(project({ canAdminister: false, filesSecondTryTickets: true }));

    expect(html).not.toContain('second try');
  });

  it('shows an owner the keys-pick checkbox and its hint', () => {
    const html = render(project({ canAdminister: true, keysPickModels: true }));

    expect(html).toMatch(/<input[^>]*type="checkbox"[^>]*checked=""[^>]*\/>Keys may set or lower picks/);
    expect(html).toContain('It can never raise or clear one.');
  });

  it('tells anyone else whether keys may pick, and who said so, with no control', () => {
    const at = '2026-03-09T00:00:00Z';
    const by = { keysPickModelsBy: 'Dana', keysPickModelsAt: at };
    const when = new Date(at).toLocaleDateString();

    const on = render(project({ canAdminister: false, keysPickModels: true, ...by }));
    expect(on).toContain(`Keys may set or lower picks, set by Dana on ${when}.`);
    expect(on).not.toContain('It can never raise or clear one.');

    const off = render(project({ canAdminister: false, keysPickModels: false, ...by }));
    expect(off).toContain(`Keys may not set picks, set by Dana on ${when}.`);

    expect(render(project({ canAdminister: false }))).toContain('Keys may not set picks.');
  });

  it('shows an owner the Board heading and the stories-on-epics checkbox', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('>Board</h2>');
    expect(html).toContain('Show stories on epics, not the board');
  });

  it('shows anyone else a sentence, and no control, where the project shows stories on epics', () => {
    const html = render(project({ canAdminister: false, storiesOnEpics: true }));

    expect(html).toContain('Stories shown on their epics.');
    expect(html).not.toContain('Show stories on epics, not the board');
  });

  it('shows anyone else a sentence where the project shows stories on the board', () => {
    const html = render(project({ canAdminister: false, storiesOnEpics: false }));

    expect(html).toContain('Stories shown on the board.');
    expect(html).not.toContain('Show stories on epics, not the board');
  });

  it('shows an owner the runner tags textarea, one tag per line', () => {
    const html = render(project({ canAdminister: true, runnerTags: ['macos', 'xcode'] }));

    expect(html).toContain('macos\nxcode');
    expect(html).not.toContain('Any runner.');
  });

  it('shows an owner the cadence box holding the days, and when the next reflection is due', () => {
    const nextDueAt = '2026-03-09T00:00:00Z';
    const html = render(
      project({ canAdminister: true, reflectionCadenceDays: 5, reflectionLastPeriodStart: '2026-03-04T00:00:00Z', reflectionNextDueAt: nextDueAt }),
    );

    expect(html).toContain('Reflects every');
    expect(html).toContain('value="5"');
    expect(html).toContain(`Next due ${new Date(nextDueAt).toLocaleDateString()}`);
  });

  it('shows an owner a blank cadence box, with no due hint, where the cadence is off', () => {
    const html = render(project({ canAdminister: true, reflectionCadenceDays: null }));

    expect(html).toContain('Reflects every');
    expect(html).not.toContain('Next due');
  });

  it('does not show a person who cannot administer the cadence box', () => {
    const html = render(project({ canAdminister: false, reflectionCadenceDays: 5, reflectionNextDueAt: '2026-03-09T00:00:00Z' }));

    expect(html).not.toContain('Reflects every');
  });

  it('tells an owner a cadence will wait for a person while a no-code declaration does not close the ticket', () => {
    const html = render(project({ canAdminister: true, reflectionCadenceDays: 5, noCodeCloses: false }));

    expect(html).toContain('Each reflection, and each hypothesis it files, will wait in review');
    expect(html).toContain('A no-code declaration closes the ticket');
  });

  it('does not tell an owner that where a no-code declaration closes the ticket', () => {
    const html = render(project({ canAdminister: true, reflectionCadenceDays: 5, noCodeCloses: true }));

    expect(html).not.toContain('Each reflection, and each hypothesis it files, will wait in review');
  });

  it('does not tell an owner that where no cadence is set', () => {
    const html = render(project({ canAdminister: true, reflectionCadenceDays: null, noCodeCloses: false }));

    expect(html).not.toContain('Each reflection, and each hypothesis it files, will wait in review');
  });

  it('does not tell a person who cannot administer the cadence box that', () => {
    const html = render(project({ canAdminister: false, reflectionCadenceDays: 5, noCodeCloses: false }));

    expect(html).not.toContain('Each reflection, and each hypothesis it files, will wait in review');
  });

  it('shows an owner a Reflect now button beside the cadence box', () => {
    const html = render(project({ canAdminister: true }));

    expect(html).toContain('Reflect now');
  });

  it('does not show a person who cannot administer the Reflect now button', () => {
    const html = render(project({ canAdminister: false }));

    expect(html).not.toContain('Reflect now');
  });

  it('summarizes the cadence as never reflecting where it is off', () => {
    const html = render(project({ reflectionCadenceDays: null }));

    expect(html).toContain('playbooks written on the board, never reflects.');
  });

  it('summarizes the cadence and the next due date where one is set', () => {
    const nextDueAt = '2026-03-09T00:00:00Z';
    const html = render(project({ reflectionCadenceDays: 5, reflectionNextDueAt: nextDueAt }));

    expect(html).toContain(`reflects every 5 day(s), next due ${new Date(nextDueAt).toLocaleDateString()}.`);
  });

  describe('the feed', () => {
    it.each(['Keeps at least', 'Asks for', 'ideas at a time', 'At most', 'brainstorms a day', 'What the feed should file about'])(
      'shows an owner the %s control',
      (text) => {
        expect(render(project({ canAdminister: true }))).toContain(text);
      },
    );

    it('disables the other controls while the floor is blank, and not once it is set', () => {
      const off = render(project({ canAdminister: true, feedFloor: null }));
      const on = render(project({ canAdminister: true, feedFloor: 5 }));

      expect(off).toContain('Columns the feed counts');
      expect(on).toContain('value="5"');
      expect(off.match(/disabled=""/g)!.length).toBeGreaterThan(on.match(/disabled=""/g)?.length ?? 0);
    });

    it('shows a person who cannot administer none of the controls, and the sentence for a feed that is on', () => {
      const html = render(project({ canAdminister: false, feedFloor: 5 }));

      expect(html).not.toContain('ideas at a time');
      expect(html).not.toContain('brainstorms a day');
      expect(html).not.toContain('What the feed should file about');
      expect(html).toContain('Keeps at least 5 ideas waiting.');
    });

    it('shows a person who cannot administer the sentence for a feed that is off', () => {
      expect(render(project({ canAdminister: false, feedFloor: null }))).toContain('Does not keep a feed of ideas.');
    });

    it('tells an owner each brainstorm will wait while a floor is set and a no-code declaration does not close the ticket', () => {
      const html = render(project({ canAdminister: true, feedFloor: 5, noCodeCloses: false }));

      expect(html).toContain('Each brainstorm will wait in review for a person to close it.');
    });

    it.each([
      ['a no-code declaration closes the ticket', { canAdminister: true, feedFloor: 5, noCodeCloses: true }],
      ['no floor is set', { canAdminister: true, feedFloor: null, noCodeCloses: false }],
      ['the reader cannot administer', { canAdminister: false, feedFloor: 5, noCodeCloses: false }],
    ])('does not tell them that where %s', (_why, over) => {
      expect(render(project(over))).not.toContain('Each brainstorm will wait in review');
    });
  });

  describe('runners reading pitches', () => {
    it('shows an owner the box, ticked by default, with the line under it', () => {
      const html = render(project({ canAdminister: true }));

      expect(html).toContain('Runners read pitches from outside');
      expect(html).toContain('A runner gives each pitch a yes or a no with a reason. A person still decides.');
    });

    // The project's own pitches are screened whichever way the switch is set.
    it.each([true, false])('tells an owner each screening will wait while a no-code declaration does not close the ticket, switch %s', (on) => {
      const html = render(project({ canAdminister: true, screensPitches: on, noCodeCloses: false }));

      expect(html).toContain('Each screening will wait in review for a person to close it.');
    });

    it.each([
      ['a no-code declaration closes the ticket', { canAdminister: true, screensPitches: true, noCodeCloses: true }],
      ['the reader cannot administer', { canAdminister: false, screensPitches: true, noCodeCloses: false }],
    ])('does not tell them that where %s', (_why, over) => {
      expect(render(project(over))).not.toContain('Each screening will wait in review');
    });

    it.each([
      [true, 'Runners read pitches from outside.'],
      [false, 'Runners do not read pitches from outside.'],
      [undefined, 'Runners read pitches from outside.'],
    ])('shows a person who cannot administer one sentence, and no box, for %s', (on, sentence) => {
      const html = render(project({ canAdminister: false, screensPitches: on }));

      expect(html).toContain(sentence);
      expect(html).not.toContain('A runner gives each pitch');
    });
  });

  describe('the auto-heal levels', () => {
    const label = (text: string) => `hatch-field__label">${text}<`;

    it('puts Priority and Pre-approval on one labelled row above Column', () => {
      const html = render(project({ canAdminister: true, autoHealBugEnabled: true }));

      const pair = html.indexOf('hatch-field-pair"');
      const column = html.indexOf(label('Column'), pair);
      expect(pair).toBeGreaterThan(-1);
      expect(column).toBeGreaterThan(pair);
      const row = html.slice(pair, column);
      expect(row).toContain(label('Priority'));
      expect(row).toContain(label('Pre-approval'));
      expect(row.indexOf(label('Priority'))).toBeLessThan(row.indexOf(label('Pre-approval')));
    });

    it('disables the whole fieldset, the pair included, with auto-filing off', () => {
      const html = render(project({ canAdminister: true, autoHealBugEnabled: false }));

      const start = html.indexOf('hatch-landing-choice" disabled');
      const column = html.indexOf(label('Column'), start);
      expect(start).toBeGreaterThan(-1);
      expect(column).toBeGreaterThan(start);
      expect(html.slice(start, column)).toContain('hatch-field-pair"');
      expect(html.slice(start, start + 60)).toContain('disabled=""');
    });
  });

  describe('the project level', () => {
    const button = (html: string) => html.match(/<button[^>]*hatch-scope-control__level[^>]*>/g) ?? [];
    const pressed = (html: string) => button(html).filter((b) => b.includes('aria-pressed="true"'));

    it('gives an owner at normal three buttons under Level, none pressed, in order', () => {
      const html = render(project({ canAdminister: true, priority: 'normal' }));

      expect(html).toContain('>Level</h2>');
      expect(button(html)).toHaveLength(3);
      expect(button(html)[0]).toContain('--expedite');
      expect(button(html)[1]).toContain('--deprioritize');
      expect(button(html)[2]).toContain('--pause');
      expect(pressed(html)).toHaveLength(0);
    });

    it('presses the down arrow alone for an owner at low', () => {
      const html = render(project({ canAdminister: true, priority: 'low' }));

      expect(pressed(html)).toHaveLength(1);
      expect(pressed(html)[0]).toContain('hatch-scope-control__level--deprioritize');
    });

    it('says what each level does under the buttons', () => {
      const html = render(project({ canAdminister: true, priority: 'normal' }));

      expect(html).toContain(
        "An expedited project&#x27;s tickets are worked first; a low one&#x27;s are worked when no other project has work; a paused one&#x27;s are not worked at all.",
      );
    });

    it('presses pause for an owner at paused', () => {
      const html = render(project({ canAdminister: true, priority: 'paused' }));

      expect(pressed(html)).toHaveLength(1);
      expect(pressed(html)[0]).toContain('hatch-scope-control__level--pause');
    });

    it('reads a paused or expedited project to a non-owner as a sentence, with no button', () => {
      const paused = render(project({ canAdminister: false, priority: 'paused' }));
      const expedited = render(project({ canAdminister: false, priority: 'expedited' }));

      expect(paused).toContain('<p>Paused.</p>');
      expect(expedited).toContain('<p>Expedited.</p>');
      expect(button(paused)).toHaveLength(0);
      expect(button(expedited)).toHaveLength(0);
    });

    it('reads a low project to a non-owner as Low priority, never as paused, with no button', () => {
      const html = render(project({ canAdminister: false, priority: 'low' }));

      expect(html).toContain('<p>Low priority.</p>');
      expect(html).not.toContain('Paused.');
      expect(button(html)).toHaveLength(0);
    });

    it('shows a non-owner a normal project neither the heading nor a sentence', () => {
      const html = render(project({ canAdminister: false, priority: 'normal' }));

      expect(html).not.toContain('>Level</h2>');
      expect(html).not.toContain('Paused.');
      expect(html).not.toContain('Expedited.');
    });
  });

  it('shows an owner the decisions limit box with the held value, and who set it', () => {
    const html = render(
      project({
        canAdminister: true,
        decisionsLimit: 6,
        decisionsLimitBy: 'Dana',
        decisionsLimitAt: '2026-03-09T00:00:00Z',
      }),
    );

    expect(html).toMatch(/Decisions limit <input[^>]*inputMode="numeric"[^>]*value="6"/);
    expect(html).toContain('Blank means no limit.');
    expect(html).toContain(`set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}`);
  });

  it('shows an owner an empty decisions limit box and no set-by line when it was never written', () => {
    const html = render(project({ canAdminister: true, decisionsLimit: null, decisionsLimitBy: null, decisionsLimitAt: null }));

    expect(html).toMatch(/Decisions limit <input[^>]*value=""/);
    expect(html).not.toContain('set by');
  });

  it('shows anyone else the decisions limit as a sentence, and no box', () => {
    const limited = render(
      project({ canAdminister: false, decisionsLimit: 6, decisionsLimitBy: 'Dana', decisionsLimitAt: '2026-03-09T00:00:00Z' }),
    );
    expect(limited).toContain(`Decisions limit of 6, set by Dana on ${new Date('2026-03-09T00:00:00Z').toLocaleDateString()}.`);
    expect(limited).not.toContain('Blank means no limit');

    const none = render(project({ canAdminister: false }));
    expect(none).toContain('No decisions limit.');
    expect(none).not.toMatch(/Decisions limit <input/);
  });

  it('links a board to the three settings on Portfolio, to an owner or not', () => {
    for (const canAdminister of [true, false]) {
      const html = render(project({ canAdminister }));
      expect(html).toContain('How fast it climbs, what agents may start and what is shaped a day are set under <strong>Pace</strong>');
      expect(html).toContain('href="/portfolio?scope=AER&amp;pace=AER"');
    }
  });

  it('holds none of the three settings', () => {
    for (const canAdminister of [true, false]) {
      const html = render(
        project({ canAdminister, areasClimbingAtOnce: 7, agentAllowancePerDay: 8, shapingDailyLimit: 12 }),
      );
      expect(html).not.toContain('Areas climbing at once');
      expect(html).not.toContain('climb at once');
      expect(html).not.toContain('Pitches an agent may start a day');
      expect(html).not.toContain('Agents may start up to');
      expect(html).not.toContain('Shaping tickets filed a day');
      expect(html).not.toContain('shaping tickets a day');
    }
  });

  it('says nothing of pace on a list', () => {
    for (const canAdminister of [true, false]) {
      expect(render(project({ kind: 'list', canAdminister }))).not.toContain('>Pace<');
    }
  });

  it('reads a member\'s account and switch as text to a person who is not an owner', () => {
    const html = render(
      project({
        members: [
          { personId: 'a', name: 'Ada', role: 'owner', forgeLogin: 'ada-dev', preApprovesPullRequests: true },
          { personId: 'b', name: 'Bea', role: 'approver', forgeLogin: 'bea-dev', preApprovesPullRequests: false },
        ],
      }),
    );

    expect(html).toContain('Opens pull requests as ada-dev, pre-approved');
    expect(html).toContain('Opens pull requests as bea-dev<');
    expect(html).not.toContain('Forge account of');
    expect(html).not.toContain('Pre-approve their outside pull requests');
  });

  it('shows nothing extra for a member with no account to a person who is not an owner', () => {
    const html = render(project({ members: [{ personId: 'a', name: 'Ada', role: 'owner' }] }));

    expect(html).not.toContain('Opens pull requests as');
  });

  it('gives an owner an account field and a switch for each member', () => {
    const html = render(
      project({ canAdminister: true, members: [{ personId: 'a', name: 'Ada', role: 'owner', forgeLogin: 'ada-dev' }] }),
    );

    expect(html).toContain('aria-label="Forge account of Ada"');
    expect(html).toContain('Pre-approve their outside pull requests');
    expect(html).toContain('This does nothing until the project files outside pull requests.');
  });

  it('draws the Ladder part between Level and Members for a board as a link to the ladder screen, and none for a list', () => {
    const board = render(project({ id: 7, canAdminister: true, kind: 'board' }));
    expect(board).toContain('>Ladder</h2>');
    expect(board.indexOf('>Level</h2>')).toBeLessThan(board.indexOf('>Ladder</h2>'));
    expect(board.indexOf('>Ladder</h2>')).toBeLessThan(board.indexOf('>Members</h2>'));
    expect(board).toContain('href="/projects/7/ladder"');
    // The plain editor is gone: no box to type the ladder into, and no proposals here.
    expect(board).not.toContain('Ladder, as YAML');
    expect(board).not.toContain('<textarea class="hatch-ladder-box"');
    expect(board).not.toContain('Proposed changes');

    expect(render(project({ kind: 'list' }))).not.toContain('>Ladder</h2>');
    expect(render(project({ kind: 'list' }))).not.toContain('/ladder"');
    // A server that predates kind sends none, and reads as a board.
    expect(render(project({}))).toContain('>Ladder</h2>');
  });

  describe('Away members', () => {
    it('says away until a date beside a member who is away, and nothing beside one who is not', () => {
      const later = new Date(Date.now() + 5 * 86_400_000).toISOString();
      const html = render(
        project({
          members: [
            { personId: 'a', name: 'Ada', role: 'owner', awayUntil: later },
            { personId: 'b', name: 'Bo', role: 'approver', awayUntil: null },
          ],
        }),
      );
      expect(html.match(/away until /g)).toHaveLength(1);
      expect(html.indexOf('<span>Ada</span>')).toBeLessThan(html.indexOf('away until '));
      expect(html.indexOf('away until ')).toBeLessThan(html.indexOf('<span>Bo</span>'));
    });
  });

  describe('Question waits', () => {
    const section = (html: string) => {
      const start = html.indexOf('hatch-question-waits');
      return html.slice(start, html.indexOf('>Board</h2>'));
    };

    it('shows an owner two empty waits that read 1 where nothing is set', () => {
      const html = section(render(project({ canAdminister: true })));
      expect(html).toContain('>Question waits</h2>');
      expect(html).toContain('Easy to undo');
      expect(html).toContain('Hard to undo');
      expect(html.match(/placeholder="1"/g)).toHaveLength(2);
      expect(html).toContain('Empty is never.');
      expect(html).toContain('Built, and the merge waits');
      expect(html).toContain('Built and merged');
      expect(html).toContain('A question nobody answers goes ahead on its recommendation after this long');
    });

    it('shows an owner the saved waits, and never as a placeholder, with who set them', () => {
      const html = section(
        render(
          project({
            canAdminister: true,
            questionClockEasyMinutes: 60,
            questionClockHardMinutes: null,
            questionClockLevel: 'merge',
            questionClockBy: 'Ada',
            questionClockAt: '2026-06-01T12:00:00Z',
          }),
        ),
      );
      expect(html).toContain('value="1"');
      expect(html).toContain('placeholder="never"');
      expect(html).not.toContain('placeholder="1"');
      expect(html).toContain('set by Ada on');
    });

    it('gives an owner a level for each grade, each with one choice checked', () => {
      const html = section(
        render(
          project({
            canAdminister: true,
            questionClockEasyMinutes: 60,
            questionClockHardMinutes: 1440,
            questionClockLevel: 'merge',
            questionClockHardLevel: 'build',
          }),
        ),
      );
      const fieldsets = html.match(/<fieldset.*?<\/fieldset>/g) ?? [];
      const checked = fieldsets.map((f) => f.match(/<input[^>]*checked=""[^>]*\/>([^<]*)/)?.[1]);
      expect(fieldsets[0]).toContain('<legend>Easy to undo, when the wait ends</legend>');
      expect(fieldsets[1]).toContain('<legend>Hard to undo, when the wait ends</legend>');
      expect(checked).toEqual(['Built and merged', 'Built, and the merge waits']);
      const names = fieldsets.map((f) => f.match(/name="([^"]*)"/)?.[1]);
      expect(names[0]).not.toBe(names[1]);
    });

    it('reads anyone else both levels where they differ', () => {
      const html = section(
        render(
          project({
            questionClockEasyMinutes: 60,
            questionClockHardMinutes: 1440,
            questionClockLevel: 'merge',
            questionClockHardLevel: 'build',
          }),
        ),
      );
      expect(html).toContain(
        'An easy question waits 1 hour, then the work is built and merged. A hard one waits 1 day, then the work is built.',
      );
    });

    it('reads anyone else the sentence and draws no control', () => {
      const html = section(
        render(
          project({
            questionClockEasyMinutes: 60,
            questionClockHardMinutes: 1440,
            questionClockLevel: 'build',
            questionClockBy: 'Ada',
            questionClockAt: '2026-06-01T12:00:00Z',
          }),
        ),
      );
      expect(html).toContain('An easy question waits 1 hour and a hard one 1 day, then the work is built.');
      expect(html).toContain('set by Ada on');
      expect(html).not.toMatch(/<(input|select|button)/);
    });

    it('gives an owner an away pair, each empty meaning the usual wait', () => {
      const html = section(render(project({ canAdminister: true })));
      expect(html).toContain('While every owner is away');
      expect(html).toContain('Easy to undo, away: how long');
      expect(html).toContain('Hard to undo, away: how long');
      expect(html.match(/placeholder="usual"/g)).toHaveLength(2);
      expect(html).toContain('Empty is the usual wait.');
    });

    it('reads a saved away pair back to an owner', () => {
      const html = section(
        render(
          project({
            canAdminister: true,
            questionClockEasyMinutes: 60,
            questionClockHardMinutes: 1440,
            questionClockLevel: 'build',
            questionClockAwayEasyMinutes: 240,
            questionClockAwayHardMinutes: 4320,
          }),
        ),
      );
      expect(html).toMatch(/aria-label="Easy to undo, away: how long"[^>]*value="4"/);
      expect(html).toMatch(/aria-label="Hard to undo, away: how long"[^>]*value="3"/);
    });

    it('reads anyone else the away pair in the one sentence', () => {
      const html = section(
        render(
          project({
            questionClockEasyMinutes: 60,
            questionClockHardMinutes: 1440,
            questionClockLevel: 'build',
            questionClockAwayEasyMinutes: 240,
            questionClockAwayHardMinutes: 4320,
          }),
        ),
      );
      expect(html).toContain('While every owner is away, an easy question waits 4 hours and a hard one 3 days, then the work is built.');
      expect(html).not.toMatch(/<(input|select|button)/);
    });

    it('tells anyone else that questions wait for a person where nothing is set', () => {
      const html = section(render(project({})));
      expect(html).toContain('Questions wait for a person.');
      expect(html).not.toContain('set by');
      expect(html).not.toMatch(/<(input|select|button)/);
    });
  });
});

describe('savedThenClose', () => {
  // The dialog cannot be mounted here (no jsdom), so the order it closes in is
  // proven on the helper both Save and Claim call; the browser case reopens it.
  it('does not close until the page has read the new state', async () => {
    let finish: () => void = () => {};
    const onClose = vi.fn();
    const onSaved = () => new Promise<void>((resolve) => (finish = resolve));

    const done = savedThenClose(onSaved, onClose);
    await Promise.resolve();
    expect(onClose).not.toHaveBeenCalled();

    finish();
    await done;
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('stays open when the read after the save fails', async () => {
    const onClose = vi.fn();

    await expect(savedThenClose(() => Promise.reject(new Error('no')), onClose)).rejects.toThrow('no');
    expect(onClose).not.toHaveBeenCalled();
  });
});
