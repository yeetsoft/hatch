import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { PlaybookRow } from './PlaybookRow';
import { PlaybookFileRowLine } from '../pages/PlaybooksPage';
import type { Playbook, PlaybookFileRowDto, Project, Status } from '../types';

// PlaybooksPage pulls in PlaybookEditDialog, whose Prompt field's
// MarkdownEditor reaches lib/clientLogger, which reads `window` at import,
// and there is no jsdom here - the same stub PlaybookEditDialog.test.tsx uses.
vi.mock('./MarkdownEditor', () => ({ MarkdownEditor: () => null }));
vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: () => {} } }));

const BASE: Playbook = {
  id: 1,
  fromStatusId: 1,
  fromStatusName: 'To Do',
  toStatusId: 2,
  toStatusName: 'In Progress',
  types: [],
  shape: 'any',
  prompt: 'Do the thing.',
  defaultPrompt: null,
  model: 'sonnet',
  effort: 'medium',
  budget: null,
  briefLimit: null,
  deniedTools: [],
  isCheck: false,
  answersQuestions: false,
  worksOutChanges: false,
  shapesAmbition: false,
  designs: false,
  splits: false,
  quietLimitSeconds: null,
  unreachableReason: null,
  maxRunSeconds: null,
  localModel: null,
  updatedAt: '2026-01-01T00:00:00Z',
  projectId: null,
  projectKey: null,
  projectName: null,
};

const STATUSES: Status[] = [
  { id: 1, name: 'To Do', sortOrder: 1, isTerminal: false, isDeferred: false, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
  { id: 2, name: 'In Progress', sortOrder: 2, isTerminal: false, isDeferred: false, isWip: false, expressSkips: false, parentPulls: false, agentFiles: false, isImplementation: false, isProtected: false, mergesPullRequest: false, runnerTags: [], color: '#888888' },
];

const ONE_PROJECT: Project[] = [
  {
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
  },
];

const TWO_PROJECTS: Project[] = [
  ...ONE_PROJECT,
  { ...ONE_PROJECT[0], id: 2, key: 'HA', name: 'Hatch' },
];

const noop = () => undefined;

function cells(html: string): string[] {
  return html.match(/<td[^>]*>.*?<\/td>/gs) ?? [];
}

const FILE_ROW: PlaybookFileRowDto = {
  fromStatusId: 1,
  fromStatusName: 'To Do',
  toStatusId: 2,
  toStatusName: 'In Progress',
  types: [],
  shape: 'any',
  prompt: 'Do the thing.',
  model: 'sonnet',
  effort: 'medium',
  budget: null,
  briefLimit: null,
  deniedTools: [],
  isCheck: false,
  quietLimitSeconds: null,
  unreachableReason: null,
  maxRunSeconds: null,
  localModel: null,
};

describe('PlaybookRow', () => {
  it('names the transition by its two ends', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).toContain('To Do');
    expect(html).toContain('In Progress');
  });

  it('names a review playbook by its one column, not an arrow', () => {
    const playbook: Playbook = { ...BASE, toStatusId: BASE.fromStatusId, toStatusName: BASE.fromStatusName };
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).toContain('review playbook');
    expect(html).not.toContain('hatch-playbook-arrow');
  });

  it('shows "any" for empty types, and a badge per type otherwise', () => {
    const anyHtml = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(anyHtml).toContain('any');
    expect(anyHtml).not.toContain('hatch-badge');

    const typed: Playbook = { ...BASE, types: ['task', 'bug'] };
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={typed} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).toContain('hatch-badge');
    expect(html).toContain('task');
    expect(html).toContain('bug');
  });

  it('shows the model and effort as plain text, each in its own cell', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).not.toContain('hatch-playbook-model-effort');
    const rowCells = cells(html);
    expect(rowCells.some((c) => c === '<td>sonnet</td>')).toBe(true);
    expect(rowCells.some((c) => c === '<td>medium</td>')).toBe(true);
  });

  it('draws no project info with a single project, and one <td> per header', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).not.toContain('All projects');
    expect(html).not.toContain('role="img"');
    // Transition, Types, Model, Effort, Delete - no Project column.
    expect(cells(html)).toHaveLength(5);
  });

  it('draws a Project cell, alongside the rest, with multiple projects', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={TWO_PROJECTS} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    // Transition, Project, Types, Model, Effort, Delete.
    expect(cells(html)).toHaveLength(6);
  });

  it('shows "board-wide" for a board-wide row, with multiple projects', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={TWO_PROJECTS} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).toContain('board-wide');
  });

  it("draws the project's own label for a scoped row, with multiple projects", () => {
    const scoped: Playbook = { ...BASE, projectId: 1, projectKey: 'AER', projectName: 'Aerospace' };
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={scoped} projects={TWO_PROJECTS} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).toContain('AER&#x27;s own');
    expect(html).not.toContain('board-wide');
  });

  it('draws no Shape, Budget, Brief limit or Denied tools', () => {
    const playbook: Playbook = {
      ...BASE,
      shape: 'leaf',
      budget: 5,
      briefLimit: 4000,
      deniedTools: ['Bash', 'WebFetch'],
    };
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).not.toContain('leaf');
    expect(html).not.toContain('>5<');
    expect(html).not.toContain('4000');
    expect(html).not.toContain('Bash');
    expect(html).not.toContain('WebFetch');
  });

  it('draws the server\'s unreachableReason, escaped, as a danger badge - and nothing when it is null', () => {
    const reason = 'it never "runs"';
    const html = renderToStaticMarkup(
      <PlaybookRow
        playbook={{ ...BASE, unreachableReason: reason }}
        projects={ONE_PROJECT}
        statuses={STATUSES}
        onEdit={noop}
        onDelete={noop}
      />,
    );
    expect(html).toContain('it never &quot;runs&quot;');
    expect(html).toContain('hatch-badge--danger');

    const reachable = renderToStaticMarkup(
      <PlaybookRow
        playbook={{ ...BASE, unreachableReason: null }}
        projects={ONE_PROJECT}
        statuses={STATUSES}
        onEdit={noop}
        onDelete={noop}
      />,
    );
    expect(reachable).not.toContain('hatch-badge--danger');
  });

  it.each([
    ['a trunk-card row (no label)', undefined],
    ['a merged main-table row (labelled)', "HA's own"],
  ])('draws the server\'s unreachableReason on %s of PlaybookFileRowLine', (_name, label) => {
    const render = (unreachableReason: string | null) =>
      renderToStaticMarkup(
        <table>
          <tbody>
            <PlaybookFileRowLine row={{ ...FILE_ROW, unreachableReason }} statuses={STATUSES} label={label} />
          </tbody>
        </table>,
      );
    const html = render('it never "runs"');
    expect(html).toContain('it never &quot;runs&quot;');
    expect(html).toContain('hatch-badge--danger');
    expect(render(null)).not.toContain('hatch-badge--danger');
  });

  it('draws a muted badge for each limit that is set, and neither when both are null', () => {
    const render = (quietLimitSeconds: number | null, maxRunSeconds: number | null) =>
      renderToStaticMarkup(
        <PlaybookRow
          playbook={{ ...BASE, quietLimitSeconds, maxRunSeconds }}
          projects={ONE_PROJECT}
          statuses={STATUSES}
          onEdit={noop}
          onDelete={noop}
        />,
      );
    const both = render(1500, 3600);
    expect(both).toContain('quiet after 1500s');
    expect(both).toContain('cut off after 3600s');
    expect(both).toContain('hatch-badge--muted');

    const neither = render(null, null);
    expect(neither).not.toContain('quiet after');
    expect(neither).not.toContain('cut off after');
    expect(neither.match(/<td/g)).toHaveLength(both.match(/<td/g)!.length);
  });

  it.each([
    ['a trunk-card row (no label)', undefined],
    ['a merged main-table row (labelled)', "HA's own"],
  ])('draws a badge for each limit that is set on %s of PlaybookFileRowLine', (_name, label) => {
    const render = (quietLimitSeconds: number | null, maxRunSeconds: number | null) =>
      renderToStaticMarkup(
        <table>
          <tbody>
            <PlaybookFileRowLine row={{ ...FILE_ROW, quietLimitSeconds, maxRunSeconds }} statuses={STATUSES} label={label} />
          </tbody>
        </table>,
      );
    const both = render(1500, 3600);
    expect(both).toContain('quiet after 1500s');
    expect(both).toContain('cut off after 3600s');

    const neither = render(null, null);
    expect(neither).not.toContain('quiet after');
    expect(neither).not.toContain('cut off after');
    expect(neither.match(/<td/g)).toHaveLength(both.match(/<td/g)!.length);
  });

  it('shows a set local model under the model, and nothing when there is none', () => {
    const render = (localModel: string | null) =>
      renderToStaticMarkup(
        <PlaybookRow playbook={{ ...BASE, localModel }} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
      );
    expect(render('fake:1b')).toContain('local: fake:1b');
    expect(render(null)).not.toContain('local:');
  });

  it('shows a repo file row local model the same way', () => {
    const render = (localModel: string | null) =>
      renderToStaticMarkup(
        <table>
          <tbody>
            <PlaybookFileRowLine row={{ ...FILE_ROW, localModel }} statuses={STATUSES} />
          </tbody>
        </table>,
      );
    expect(render('fake:1b')).toContain('local: fake:1b');
    expect(render(null)).not.toContain('local:');
  });

  it('has an ungated Delete button, outside the open button', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    const deleteButton = /<button[^>]*>Delete<\/button>/.exec(html)![0];
    expect(deleteButton).not.toContain('disabled');
  });

  it('shows the warning badge for a check with no denied tools, and in no other case', () => {
    const uncheckedCheck: Playbook = { ...BASE, isCheck: true, deniedTools: [] };
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={uncheckedCheck} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).toContain('hatch-badge--danger');

    const guardedCheck: Playbook = { ...BASE, isCheck: true, deniedTools: ['Bash'] };
    const guardedHtml = renderToStaticMarkup(
      <PlaybookRow playbook={guardedCheck} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(guardedHtml).not.toContain('hatch-badge--danger');

    const notCheck: Playbook = { ...BASE, isCheck: false, deniedTools: [] };
    const notCheckHtml = renderToStaticMarkup(
      <PlaybookRow playbook={notCheck} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(notCheckHtml).not.toContain('hatch-badge--danger');
  });

  it('shows the answers-questions badge on a flagged row only', () => {
    const show = (playbook: Playbook) =>
      renderToStaticMarkup(
        <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
      );
    expect(show({ ...BASE, answersQuestions: true })).toContain('answers questions');
    expect(show(BASE)).not.toContain('answers questions');
    expect(show({ ...BASE, isCheck: true, deniedTools: ['Bash'] })).not.toContain('answers questions');
  });

  it('shows the works-out-changes badge on a flagged row only', () => {
    const show = (playbook: Playbook) =>
      renderToStaticMarkup(
        <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
      );
    expect(show({ ...BASE, worksOutChanges: true })).toContain('works out changes');
    expect(show(BASE)).not.toContain('works out changes');
    expect(show({ ...BASE, isCheck: true, deniedTools: ['Bash'] })).not.toContain('works out changes');
  });

  it('shows the shapes-an-ambition badge on a flagged row only', () => {
    const show = (playbook: Playbook) =>
      renderToStaticMarkup(
        <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
      );
    expect(show({ ...BASE, shapesAmbition: true })).toContain('shapes an ambition');
    expect(show(BASE)).not.toContain('shapes an ambition');
    expect(show({ ...BASE, worksOutChanges: true })).not.toContain('shapes an ambition');
  });

  it('shows the designs badge on a flagged row only', () => {
    const show = (playbook: Playbook) =>
      renderToStaticMarkup(
        <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
      );
    expect(show({ ...BASE, designs: true })).toContain('>designs<');
    expect(show(BASE)).not.toContain('>designs<');
    expect(show({ ...BASE, shapesAmbition: true })).not.toContain('>designs<');
  });

  it('shows the splits badge, and Any open column in place of the two pills, on a flagged row only', () => {
    const show = (playbook: Playbook) =>
      renderToStaticMarkup(
        <PlaybookRow playbook={playbook} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
      );
    const flagged = show({ ...BASE, splits: true });
    expect(flagged).toContain('>splits<');
    expect(flagged).toContain('Any open column');
    expect(flagged).toContain('aria-label="Edit Any open column"');
    expect(flagged).not.toContain('hatch-playbook-arrow');
    expect(flagged).not.toContain('can never run');
    expect(show(BASE)).not.toContain('>splits<');
    expect(show(BASE)).not.toContain('Any open column');
    expect(show({ ...BASE, designs: true })).not.toContain('>splits<');
  });

  it('shows the note badge only when passed a note', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).not.toContain('overridden by the file');

    const notedHtml = renderToStaticMarkup(
      <PlaybookRow
        playbook={BASE}
        projects={ONE_PROJECT}
        statuses={STATUSES}
        note="overridden by the file"
        onEdit={noop}
        onDelete={noop}
      />,
    );
    expect(notedHtml).toContain('overridden by the file');
  });

  it('adds the dimmed class to the row only when passed dimmed', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).not.toContain('hatch-playbook-row--dimmed');

    const falseHtml = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} dimmed={false} onEdit={noop} onDelete={noop} />,
    );
    expect(falseHtml).not.toContain('hatch-playbook-row--dimmed');

    const dimmedHtml = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} dimmed onEdit={noop} onDelete={noop} />,
    );
    expect(dimmedHtml).toContain('hatch-playbook-row--dimmed');
  });

  it("shows the operator's-own-wording badge only for a prompt that differs from a prescribed one", () => {
    const wording = 'the operator&#x27;s own wording';
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(html).not.toContain(wording);

    const unchanged: Playbook = { ...BASE, defaultPrompt: BASE.prompt };
    const unchangedHtml = renderToStaticMarkup(
      <PlaybookRow playbook={unchanged} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(unchangedHtml).not.toContain(wording);

    const overridden: Playbook = { ...BASE, defaultPrompt: 'Do it differently.' };
    const overriddenHtml = renderToStaticMarkup(
      <PlaybookRow playbook={overridden} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    expect(overriddenHtml).toContain(wording);
  });

  it('opens with a real, focusable button distinct from Delete', () => {
    const html = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={ONE_PROJECT} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    const openButton = /<button[^>]*class="hatch-playbook-row-open"[^>]*>/.exec(html);
    expect(openButton).not.toBeNull();
    expect(openButton![0]).toContain('aria-label="Edit To Do to In Progress"');
    expect(html.match(/<button/g)?.length).toBe(2);

    const deleteButton = /<button[^>]*>Delete<\/button>/.exec(html)![0];
    expect(deleteButton).not.toContain('aria-label="Edit');
    expect(html.match(/aria-label="Edit/g)?.length).toBe(1);
  });

  it('has the same cell count as the matching file row line, under a project filter', () => {
    const rowHtml = renderToStaticMarkup(
      <PlaybookRow playbook={BASE} projects={TWO_PROJECTS} statuses={STATUSES} onEdit={noop} onDelete={noop} />,
    );
    const fileHtml = renderToStaticMarkup(
      <table>
        <tbody>
          <PlaybookFileRowLine row={FILE_ROW} statuses={STATUSES} label="HA's own" />
        </tbody>
      </table>,
    );
    expect(cells(fileHtml)).toHaveLength(cells(rowHtml).length);
  });
});
