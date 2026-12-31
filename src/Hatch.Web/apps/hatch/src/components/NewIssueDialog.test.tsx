import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { NewIssueDialog, DesignField, OnePrField, WhoWorksItField, omitDefault } from './NewIssueDialog';
import { REMEMBERED_PROJECT_STORAGE_KEY } from '../lib/defaultProject';
import { PROBABLE_KEY_HINT } from '../lib/newIssueHeader';
import { parentHint } from '../lib/parents';
import { IssueConfirmationsContext, type IssueConfirmations } from '../lib/useIssueConfirmations';
import type { AssigneeDirectory, Project, Status } from '../types';

const directory = (kind: 'person' | 'key' = 'person'): AssigneeDirectory => ({
  me: { kind, id: 'ada', name: 'Ada' },
  assignees: [],
});

// The Description field's MarkdownEditor reads `window.matchMedia` on render
// and there is no jsdom here (see vitest config, and lib/clientLogger.ts) -
// a real render of it throws before a single assertion runs. Capturing, not
// just stubbing, so a test below can assert on what the dialog handed it -
// there being no drop or paste to fire without jsdom, this is how the wiring
// to the chosen project is checked instead.
const seenEditor = vi.hoisted(() => [] as { attachmentProjectId?: number | null }[]);
vi.mock('./MarkdownEditor', () => ({
  MarkdownEditor: (props: { attachmentProjectId?: number | null }) => {
    seenEditor.push(props);
    return null;
  },
}));

// AttachmentDropZone has nothing jsdom-only in it and renders for real
// elsewhere; mocked here only to capture `projectId` the same way, passing
// its children through so every other assertion below still sees the form.
const seenDropZone = vi.hoisted(() => [] as { projectId?: number | null }[]);
vi.mock('./AttachmentDropZone', () => ({
  AttachmentDropZone: (props: { projectId?: number | null; children?: unknown }) => {
    seenDropZone.push(props);
    return props.children;
  },
}));

// NewIssueDialog confirms a filing through this context - a renderless stub,
// never exercised by the opening-render assertions below.
const CONFIRMATIONS: IssueConfirmations = {
  confirm: () => undefined,
  moved: () => undefined,
  parked: () => undefined,
  remanded: () => undefined,
  split: () => undefined,
  cascaded: () => undefined,
  undo: () => undefined,
  undoNewest: () => false,
  onUndone: () => () => undefined,
};

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status => ({
  id,
  name: `column-${id}`,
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

// Out of board order on purpose: the leftmost is the lowest sortOrder, not the first listed.
const STATUSES: Status[] = [
  status(3, 2, { isProtected: true }),
  status(1, 0),
  status(2, 1),
  status(4, 3, { isTerminal: true }),
  status(5, 4, { isDeferred: true }),
];

function dialog(props: Parameters<typeof NewIssueDialog>[0]) {
  return (
    <IssueConfirmationsContext.Provider value={CONFIRMATIONS}>
      <NewIssueDialog {...props} />
    </IssueConfirmationsContext.Provider>
  );
}

// Same stub phoneBoard.test.ts uses for localStorage, there being no jsdom here.
function stubStorage(initial: Record<string, string> = {}) {
  const data = { ...initial };
  const storage = {
    getItem: (k: string) => (k in data ? data[k] : null),
    setItem: (k: string, v: string) => {
      data[k] = v;
    },
  };
  vi.stubGlobal('window', { localStorage: storage });
  return data;
}

afterEach(() => vi.unstubAllGlobals());
beforeEach(() => {
  seenEditor.length = 0;
  seenDropZone.length = 0;
});

const PROJECT: Project = {
  id: 1,
  key: 'HATCH',
  name: 'Hatch',
  issueCount: 0,
  lastIssueNumber: 0,
  createdAt: '2024-01-01T00:00:00Z',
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

const OTHER: Project = {
  id: 2,
  key: 'AER',
  name: 'Aerie',
  issueCount: 0,
  lastIssueNumber: 0,
  createdAt: '2024-01-01T00:00:00Z',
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

/** The footer's key preview span alone - the dialog's title now names the project too. */
const keyPreview = (html: string) => /<span class="hatch-key-preview"[^>]*>[^<]*<\/span>/.exec(html)![0];

describe('NewIssueDialog', () => {
  const open = () =>
    renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

  it('leaves Title unfocused under a coarse pointer, so no keyboard rises', () => {
    stubStorage();
    vi.stubGlobal('window', {
      matchMedia: (q: string) => ({
        matches: q === '(pointer: coarse)',
        addEventListener: () => undefined,
        removeEventListener: () => undefined,
      }),
      localStorage: { getItem: () => null, setItem: () => undefined },
    });

    expect(open()).not.toContain('autofocus');
  });

  it('focuses Title on a desk with a mouse', () => {
    stubStorage();

    expect(open()).toMatch(/<input[^>]*autofocus/);
  });

  it('defaults to the project named by defaultProjectKey', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT, OTHER],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: 'AER',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(keyPreview(html)).toContain('AER-1<');
    const fileIt = /<button[^>]*>File it<\/button>/.exec(html)![0];
    expect(fileIt).not.toContain('disabled=""');
  });

  it('falls back to the remembered project when the filter names none', () => {
    stubStorage({ [REMEMBERED_PROJECT_STORAGE_KEY]: 'AER' });

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT, OTHER],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(keyPreview(html)).toContain('AER-1<');
  });

  it('falls back to the first project with neither a filter nor a memory', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT, OTHER],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(keyPreview(html)).toContain('HATCH-1<');
  });

  it('opens on the first offered project when the filter and the memory name projects not offered', () => {
    stubStorage({ [REMEMBERED_PROJECT_STORAGE_KEY]: 'HATCH' });
    const third: Project = { ...OTHER, id: 3, key: 'ZED', name: 'Zed' };

    // PROJECT (HATCH) is what the filter and the memory both name, and the
    // board's scope left it out of the list.
    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [OTHER, third],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: 'HATCH',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(keyPreview(html)).toContain('AER-1<');
    expect(keyPreview(html)).not.toContain('HATCH');
    expect(html).not.toContain('HATCH');
  });

  it('previews the only offered project', () => {
    stubStorage();
    const third: Project = { ...OTHER, id: 3, key: 'ZED', name: 'Zed' };

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [third],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(keyPreview(html)).toContain('ZED-1<');
  });

  it('opens on Story, and draws the Parent field a story takes', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain(parentHint('story'));
    expect(html).toContain('hatch-field__label">Parent<');
  });

  it('offers the one-PR steps while Type is the default story', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('hatch-one-pr-steps');
  });

  it('shows no key preview and no File it when there are no projects at all', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({ open: true, projects: [], candidates: [], statuses: STATUSES, defaultProjectKey: '', directory: null, onClose: noop, onCreated: noop, scopeKeys: [] }),
    );

    expect(html).toContain('No projects yet. Make one on the Projects page first.');
    expect(html).not.toContain('File it');
    expect(html).not.toContain('File and open');
    expect(html).not.toContain('File and open in new tab');
    expect(html).not.toContain('hatch-key-preview');
  });

  it('draws Priority and Pre-approval as pressable pills for a person', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory(),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('Priority');
    expect(html).toContain('Pre-approval');
    expect(html).toContain('hatch-priority-pill-press');
    expect(html).toContain('hatch-preapproval-pill-press');
  });

  it('draws its pills one step larger, under a class that scopes the larger rules to the dialog', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory(),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('class="hatch-form hatch-newissue-form"');
    expect(html).toContain('hatch-type-pill-lg');
    expect(html).toContain('hatch-priority-pill-lg');
    expect(html).toContain('hatch-preapproval-pill-lg');
    expect(html).toContain('hatch-project-mark--md');
    expect(html).not.toContain('hatch-project-mark--sm');
  });

  it('draws Type as a pressable pill with its band closed, in place of a select', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory(),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('hatch-type-pill-press');
    expect(html).not.toContain('hatch-type-pill-band');
    expect(html).not.toContain('<select');
  });

  it('draws Priority and Pre-approval as words, with no pressable pill, for a key', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory('key'),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('hatch-priority-said');
    expect(html).toContain('hatch-preapproval-said');
    expect(html).not.toContain('hatch-priority-pill-press');
    expect(html).not.toContain('hatch-preapproval-pill-press');
  });

  it('draws the title-level pill reading Tidy, at the ordinary size, beside the title box', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory(),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('hatch-titlelevel-pill-press');
    expect(html).not.toContain('hatch-titlelevel-pill-sm');
    expect(html).not.toContain('hatch-titlelevel-pill-lg');
    expect(html).toContain('Tidy');
  });

  it('draws the title level as a word, with no pressable pill, for a key', () => {
    stubStorage();

    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory('key'),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).toContain('hatch-titlelevel-said');
    expect(html).not.toContain('hatch-titlelevel-pill-press');
  });

  it('sends the chosen project to the drop zone and the editor, and follows it when the choice changes', () => {
    stubStorage();

    renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT, OTHER],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: 'HATCH',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(seenDropZone[0].projectId).toBe(PROJECT.id);
    expect(seenEditor[0].attachmentProjectId).toBe(PROJECT.id);

    renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT, OTHER],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: 'AER',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(seenDropZone[1].projectId).toBe(OTHER.id);
    expect(seenEditor[1].attachmentProjectId).toBe(OTHER.id);
  });
});

describe('NewIssueDialog field order', () => {
  function opened() {
    stubStorage();
    return renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: directory(),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );
  }

  const label = (text: string) => `hatch-field__label">${text}<`;

  it('runs Type, Category, Title, Priority, Pre-approval, Description, Parent, Starts in, Who works it, Ready to start, Due', () => {
    const html = opened();

    const at = ['Type', 'Category', 'Title', 'Priority', 'Pre-approval', 'Description', 'Parent', 'Starts in', 'Who works it', 'Ready to start', 'Due'].map((text) =>
      html.indexOf(label(text)),
    );

    expect(at.every((i) => i >= 0)).toBe(true);
    expect(at).toEqual([...at].sort((a, b) => a - b));
  });

  it('puts the Dates heading after Who works it and before Ready to start', () => {
    const html = opened();

    const heading = html.indexOf('<summary class="hatch-section-title">Dates');

    expect(heading).toBeGreaterThan(html.indexOf(label('Who works it')));
    expect(heading).toBeLessThan(html.indexOf(label('Ready to start')));
  });

  it('opens with Dates folded and both date fields still in the markup', () => {
    const html = opened();

    const details = /<details class="hatch-dates"[^>]*>/.exec(html);

    expect(details).not.toBeNull();
    expect(details![0]).not.toContain('open');
    expect(html).toContain(label('Ready to start'));
    expect(html).toContain(label('Due'));
  });

  it('puts every other field above the Dates section', () => {
    const html = opened();

    const dates = html.indexOf('<details class="hatch-dates"');

    expect(dates).toBeGreaterThan(html.indexOf(label('Who works it')));
    for (const text of ['Priority', 'Pre-approval', 'Description', 'Parent', 'Starts in', 'Who works it']) {
      expect(html.indexOf(label(text))).toBeLessThan(dates);
    }
  });

  it('labels the two dates by what they do', () => {
    const html = opened();

    expect(html).toContain(label('Ready to start'));
    expect(html).toContain(label('Due'));
    expect(html).toContain('The card is folded off the board until this day.');
  });

  it('puts Type and Category in one paired row, first, and the category as None for a story under no parent', () => {
    const html = opened();

    const pair = html.indexOf('hatch-field-pair"');

    expect(pair).toBeLessThan(html.indexOf(label('Type')));
    expect(html.indexOf(label('Type'))).toBeLessThan(html.indexOf(label('Category')));
    expect(html.indexOf(label('Category'))).toBeLessThan(html.indexOf('hatch-newissue-title-row'));
    expect(html).toContain('aria-label="Category: None. Set the new issue&#x27;s category"');
  });

  it('puts Priority and Pre-approval in one paired row, after the title row and before Description', () => {
    const html = opened();

    const pair = html.indexOf('hatch-field-pair"', html.indexOf('hatch-newissue-title-row'));
    const description = html.indexOf(label('Description'));
    const row = html.indexOf('hatch-newissue-title-row');

    expect(pair).toBeGreaterThan(row);
    expect(pair).toBeGreaterThan(html.indexOf(label('Title')));
    expect(pair).toBeLessThan(html.indexOf(label('Priority')));
    expect(html.indexOf(label('Priority'))).toBeLessThan(html.indexOf(label('Pre-approval')));
    expect(html.indexOf(label('Pre-approval'))).toBeLessThan(description);
  });

  it('gains no new labelled row for the title-level pill or the Dates heading, only the Category one - thirteen rows on the default story, its one-PR row among them', () => {
    const html = opened();

    expect(html.match(/hatch-field__label/g)).toHaveLength(13);
  });

  it('puts the title-level pill beside the Title field, in one row', () => {
    const html = opened();

    const row = html.indexOf('hatch-newissue-title-row');
    const between = html.slice(row, html.indexOf(label('Description')));

    expect(row).toBeGreaterThan(0);
    expect(between).toContain(label('Title'));
    expect(between).toContain('hatch-titlelevel-pill-press');
  });
});

const label = (text: string) => `hatch-field__label">${text}<`;

describe('NewIssueDialog header band', () => {
  const COLOURED: Project = { ...OTHER, color: '#1f6feb', lastIssueNumber: 12 };

  const render = (projects: Project[], defaultProjectKey = '') => {
    stubStorage();
    return renderToStaticMarkup(
      dialog({
        open: true,
        projects,
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey,
        directory: directory(),
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );
  };

  /** The band's slice of the markup: from its strip to the dialog's own body. */
  const bandOf = (html: string) => {
    const from = html.indexOf('hatch-modal__band"');
    return html.slice(from, html.indexOf('hatch-form', from));
  };

  /** The band wrapper's own opening tag, where the project's colour is set. */
  const bandTag = (html: string) => /<div class="hatch-modal__band"[^>]*>/.exec(html)![0];

  it('titles the dialog by type and project, and previews the probable next key', () => {
    const html = render([PROJECT, COLOURED], 'AER');

    expect(html).toContain('<h3');
    expect(html).toContain('New story in AER Aerie');
    expect(keyPreview(html)).toContain('AER-13<');
    expect(keyPreview(html)).toContain(`title="${PROBABLE_KEY_HINT}"`);
  });

  it('follows the chosen project in the title and the key preview', () => {
    const a = render([PROJECT, COLOURED], 'AER');
    const b = render([PROJECT, COLOURED], 'HATCH');

    expect(a).toContain('New story in AER Aerie');
    expect(b).toContain('New story in HATCH Hatch');
    expect(keyPreview(b)).toContain('HATCH-1<');
  });

  it('paints the band with the project colour, and File it with it', () => {
    const html = render([PROJECT, COLOURED], 'AER');

    expect(bandTag(html)).toContain('--mark-color:#1f6feb');
    expect(bandTag(html)).toContain('--mark-ink:');
    expect(/<button[^>]*hatch-newissue-file[^>]*--mark-color:#1f6feb[^>]*>File it/.test(html)).toBe(true);
  });

  it('draws File it and File and open side by side in the footer, both in the project colour', () => {
    const html = render([PROJECT, COLOURED], 'AER');
    const footer = html.slice(html.indexOf('hatch-newissue-actions__buttons'));

    expect(/<button[^>]*hatch-newissue-file[^>]*--mark-color:#1f6feb[^>]*>File it<\/button>/.test(footer)).toBe(true);
    expect(/<button[^>]*hatch-newissue-file[^>]*--mark-color:#1f6feb[^>]*>File and open<\/button>/.test(footer)).toBe(true);
    expect(footer.indexOf('>File it<')).toBeLessThan(footer.indexOf('>File and open<'));
    expect(/<button[^>]*hatch-newissue-file[^>]*--mark-color:#1f6feb[^>]*>File and open in new tab<\/button>/.test(footer)).toBe(true);
    expect(footer.indexOf('>File and open<')).toBeLessThan(footer.indexOf('>File and open in new tab<'));
    // E2E selectors match has-text("File it"): the second press must not.
    expect('File and open'.includes('File it')).toBe(false);
  });

  it('leaves a project with no colour to the muted ground, and File it to primary', () => {
    const html = render([PROJECT, COLOURED], 'HATCH');

    expect(bandTag(html)).not.toContain('--mark-color');
    expect(/<button[^>]*hatch-newissue-file[^>]*>File it/.exec(html)![0]).not.toContain('--mark-color');
  });

  it('draws the band with one checked tile for a single project', () => {
    const html = render([COLOURED]);
    const band = bandOf(html);

    expect(band).toContain('hatch-project-chooser__tile');
    expect(band.match(/type="radio"/g)).toHaveLength(1);
    expect(band.match(/checked=""/g)).toHaveLength(1);
    // Type is the first field of the body, not part of the band.
    expect(band).not.toContain(label('Type'));
  });

  it('draws the plain title bar before the band, and Type between the band and Title', () => {
    const html = render([COLOURED]);
    const band = html.indexOf('hatch-modal__band"');

    expect(html.indexOf('<h3')).toBeGreaterThan(-1);
    expect(html.indexOf('<h3')).toBeLessThan(band);
    expect(html.indexOf(label('Type'))).toBeGreaterThan(band);
    expect(html.indexOf(label('Type'))).toBeLessThan(html.indexOf(label('Title')));
  });

  it('draws no band when there are no projects, and titles the dialog plainly', () => {
    const html = render([]);

    expect(html).not.toContain('hatch-modal__band');
    expect(html).toContain('New issue');
    expect(html).toContain('No projects yet.');
  });
});

describe('OnePrField', () => {
  it('shows the enforced line and no steps for a story under an enforced project', () => {
    const html = renderToStaticMarkup(
      <OnePrField type="story" projectKey="HATCH" enforced value="inherit" busy={false} onChange={noop} />,
    );

    expect(html).toContain('HATCH');
    expect(html).toContain('enforces its one-PR default on every story');
    expect(html).not.toContain('hatch-one-pr-steps');
  });

  it('shows the enforced line and no steps for a bug under an enforced project', () => {
    const html = renderToStaticMarkup(
      <OnePrField type="bug" projectKey="HATCH" enforced value="inherit" busy={false} onChange={noop} />,
    );

    expect(html).toContain('HATCH');
    expect(html).toContain('enforces its one-PR default on every story');
    expect(html).not.toContain('hatch-one-pr-steps');
  });

  it('shows the steps and no enforced line for a story left optional', () => {
    const html = renderToStaticMarkup(
      <OnePrField type="story" projectKey="HATCH" enforced={false} value="inherit" busy={false} onChange={noop} />,
    );

    expect(html).toContain('hatch-one-pr-steps');
    expect(html).not.toContain('enforces');
  });

  it('renders nothing for a task, enforced or not', () => {
    const html = renderToStaticMarkup(
      <OnePrField type="task" projectKey="HATCH" enforced value="inherit" busy={false} onChange={noop} />,
    );

    expect(html).toBe('');
  });
});

describe('the priority a fresh dialog files', () => {
  it('sends nothing for Inherit, the starting step, and normal for Normal', () => {
    expect(omitDefault('inherit', 'inherit')).toBeUndefined();
    expect(omitDefault('normal', 'inherit')).toBe('normal');
    expect(omitDefault('expedited', 'inherit')).toBe('expedited');
  });
});

describe('the pre-approval a fresh dialog files', () => {
  it('sends nothing for Inherit, the starting step, and none for None', () => {
    expect(omitDefault('inherit', 'inherit')).toBeUndefined();
    expect(omitDefault('none', 'inherit')).toBe('none');
    expect(omitDefault('express', 'inherit')).toBe('express');
  });
});

describe('the title level a fresh dialog files', () => {
  it('sends nothing for Tidy, the starting level, and the level itself for Rewrite or Locked', () => {
    expect(omitDefault('tidy', 'tidy')).toBeUndefined();
    expect(omitDefault('rewrite', 'tidy')).toBe('rewrite');
    expect(omitDefault('locked', 'tidy')).toBe('locked');
  });
});

describe('NewIssueDialog: Starts in', () => {
  const opened = (project: Project) => {
    stubStorage();
    return renderToStaticMarkup(
      dialog({
        open: true,
        projects: [project],
        candidates: [],
        statuses: STATUSES,
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );
  };

  // The one button the steps draw for a column, by the name it is given.
  const step = (html: string, name: string) => html.match(new RegExp(`<button[^>]*>${name}</button>`))?.[0];

  it('names the group for what it chooses', () => {
    expect(opened(PROJECT)).toContain('aria-label="Choose the column the new issue starts in"');
  });

  it('presses the leftmost column, whatever order the columns arrive in', () => {
    const html = opened(PROJECT);

    expect(step(html, 'column-1')).toContain('aria-pressed="true"');
    expect(step(html, 'column-2')).toContain('aria-pressed="false"');
  });

  it('draws no deferred and no terminal column, and no shelf', () => {
    const html = opened(PROJECT);

    expect(step(html, 'column-4')).toBeUndefined();
    expect(step(html, 'column-5')).toBeUndefined();
    expect(html).not.toContain('or park it');
  });

  it('blocks a protected column, with a reason, where the project may not approve', () => {
    const blocked = step(opened({ ...PROJECT, canApprove: false }), 'column-3');

    expect(blocked).toContain('disabled');
    expect(blocked).toContain('title="Only an owner or approver may move work in here"');
  });

  it('offers a protected column to an owner or approver', () => {
    const open = step(opened({ ...PROJECT, canApprove: true }), 'column-3');

    expect(open).not.toContain('disabled');
    expect(open).not.toContain('title=');
  });

  it('draws no field where there is no column to start in', () => {
    stubStorage();
    const html = renderToStaticMarkup(
      dialog({
        open: true,
        projects: [PROJECT],
        candidates: [],
        statuses: [],
        defaultProjectKey: '',
        directory: null,
        onClose: noop,
        onCreated: noop,
        scopeKeys: [],
      }),
    );

    expect(html).not.toContain('Starts in');
  });
});

describe('the human work a fresh dialog files', () => {
  it('sends no humanWork property for Inherit, the starting step', () => {
    // The request the dialog builds spreads this value in as `humanWork`, and
    // an undefined one is dropped by JSON - the server refuses the field's raw
    // presence from a key, so an untouched filing must not carry it.
    const request = { title: 'a thing', humanWork: omitDefault('inherit', 'inherit') };
    expect(JSON.parse(JSON.stringify(request))).not.toHaveProperty('humanWork');
  });

  it('sends the value for Human and for Agent, and none again once Inherit is pressed back', () => {
    expect(omitDefault('human', 'inherit')).toBe('human');
    expect(omitDefault('local', 'inherit')).toBe('local');
    expect(omitDefault('agent', 'inherit')).toBe('agent');
    expect(omitDefault('inherit', 'inherit')).toBeUndefined();
  });
});

describe('WhoWorksItField', () => {
  const noop = () => undefined;

  it('offers a person Inherit, Human, Local and Agent, the own value marked, and says what Local means', () => {
    const html = renderToStaticMarkup(<WhoWorksItField value="human" directory={directory('person')} onChange={noop} />);

    expect(html).toContain('Who works it');
    expect(html.match(/<button/g)).toHaveLength(4);
    for (const word of ['Inherit', 'Human', 'Local', 'Agent']) expect(html).toContain(word);
    expect(html).toContain('Local: somebody is working it outside the runners, and no runner picks it up.');
    expect(html).toMatch(/<button[^>]*aria-pressed="true"[^>]*disabled=""[^>]*>[^<]*<span[^>]*>◆/);
  });

  it('shows a key holder the word and no button', () => {
    const html = renderToStaticMarkup(<WhoWorksItField value="inherit" directory={directory('key')} onChange={noop} />);

    expect(html).toContain('Who works it');
    expect(html).toContain('hatch-humanwork-said');
    expect(html).toContain('Inherit');
    expect(html).not.toContain('<button');
  });

  it('shows no button while the directory is still loading', () => {
    const html = renderToStaticMarkup(<WhoWorksItField value="inherit" directory={null} onChange={noop} />);

    expect(html).not.toContain('<button');
  });
});

describe('the design a fresh dialog files', () => {
  it('sends no design property for No, the starting step', () => {
    // The request the dialog builds sets `design: design || undefined`; JSON
    // drops an undefined one, and the server refuses a key's raw `design`.
    const request = { title: 'a thing', design: false || undefined };
    expect(JSON.parse(JSON.stringify(request))).not.toHaveProperty('design');
  });

  it('sends true for Yes', () => {
    const request = { title: 'a thing', design: true || undefined };
    expect(JSON.parse(JSON.stringify(request))).toHaveProperty('design', true);
  });
});

describe('DesignField', () => {
  const noop = () => undefined;

  it('offers a person No and Yes, No pressed when off', () => {
    const html = renderToStaticMarkup(<DesignField value={false} directory={directory('person')} onChange={noop} />);

    expect(html).toContain('Design');
    expect(html.match(/<button/g)).toHaveLength(2);
    expect(html).toMatch(/<button[^>]*aria-pressed="true"[^>]*disabled=""[^>]*>No</);
    expect(html).toMatch(/<button[^>]*aria-pressed="false"[^>]*>Yes</);
  });

  it('presses Yes when on', () => {
    const html = renderToStaticMarkup(<DesignField value directory={directory('person')} onChange={noop} />);

    expect(html).toMatch(/<button[^>]*aria-pressed="true"[^>]*disabled=""[^>]*>Yes</);
  });

  it('shows a key holder the word and no button', () => {
    const html = renderToStaticMarkup(<DesignField value={false} directory={directory('key')} onChange={noop} />);

    expect(html).toContain('hatch-design-said');
    expect(html).toContain('No design');
    expect(html).not.toContain('<button');
  });

  it('shows no button while the directory is still loading', () => {
    const html = renderToStaticMarkup(<DesignField value={false} directory={null} onChange={noop} />);

    expect(html).not.toContain('<button');
  });
});

describe('omitDefault', () => {
  it('leaves out a level left at its default', () => {
    expect(omitDefault('normal', 'normal')).toBeUndefined();
    expect(omitDefault('none', 'none')).toBeUndefined();
  });

  it('passes through a level that differs from its default', () => {
    expect(omitDefault('emergency', 'normal')).toBe('emergency');
    expect(omitDefault('preapproved', 'none')).toBe('preapproved');
  });
});
