import { readFileSync } from 'node:fs';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { IssuePeek } from './IssuePeek';
import type { IssueCard, Status } from '../types';

// The Description field's MarkdownEditor reads `window.matchMedia` on render
// and there is no jsdom here (see vitest config, and lib/clientLogger.ts) -
// a real render of it throws before a single assertion runs. Nothing below
// touches Description, so a stub costs nothing these tests care about. Same
// fix as NewIssueDialog.test.tsx.
vi.mock('./MarkdownEditor', () => ({ MarkdownEditor: () => null }));

// Records the props the peek hands Modal, which is what its Escape listener
// and its X both call. The real Modal still renders, so the markup tests are
// unaffected. Hoisted because vi.mock is.
const recorded = vi.hoisted(() => ({ props: null as null | { onClose: () => void } }));
vi.mock('@hatch/ui', async (importOriginal) => {
  const ui = await importOriginal<typeof import('@hatch/ui')>();
  return {
    ...ui,
    Modal: (p: Parameters<typeof ui.Modal>[0]) => {
      recorded.props = p;
      return ui.Modal(p);
    },
  };
});

/* No DOM here, so this checks the two branches useStandalone() drives and not
   layout: that's docs/browser-testing.md's, not the operator's alone. */
const noop = () => undefined;

afterEach(() => vi.unstubAllGlobals());

const status = (over: Partial<Status> = {}): Status => ({
  id: 1,
  name: 'To Do',
  sortOrder: 0,
  isTerminal: false,
  isDeferred: false,
  isWip: true,
  expressSkips: false,
  parentPulls: false,
  agentFiles: false,
  isImplementation: false,
  isProtected: false,
  mergesPullRequest: false,
  runnerTags: [],
  color: '#888888',
  ...over,
});

const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'AER-1',
  projectKey: 'AER',
  type: 'task',
  title: 'A task',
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

const render = (onClose: () => void = noop, overCard: Partial<IssueCard> = {}, humanBelow?: IssueCard[]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <IssuePeek
        card={card(overCard)}
        status={status()}
        statuses={[status()]}
        directory={null}
        humanBelow={humanBelow}
        onExpedited={noop}
        onMove={() => Promise.resolve()}
        onRemand={() => {}}
        onDelete={() => Promise.resolve()}
        onClose={onClose}
      />
    </MemoryRouter>,
  );

describe('IssuePeek', () => {
  it('shows "New tab" beside "Open the issue" when not standalone', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render();

    expect(html).toContain('New tab');
    expect(html).toContain('Open the issue');
  });

  it('says the category of a feature or a bug, and nothing for none or absent', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    expect(render(noop, { category: 'bug' })).toMatch(/hatch-peek-category bug[^>]*>.*Bug/);
    expect(render(noop, { category: 'feature' })).toMatch(/hatch-peek-category feature[^>]*>.*Feature/);
    expect(render(noop, { category: 'none' })).not.toContain('hatch-peek-category');
    expect(render()).not.toContain('hatch-peek-category');
  });

  it('draws the effective level and its source for a card set to inherit', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render(noop, { priority: 'expedited', priorityOwn: 'inherit', priorityFrom: 'AER-9' });

    expect(html).toContain('Expedited · inherited from AER-9');
    expect(html).not.toContain('Inherit');
  });

  it('draws the effective pre-approval level and its source for a card set to inherit', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render(noop, { preApproval: 'express', preApprovalOwn: 'inherit', preApprovalFrom: 'AER-9' });

    expect(html).toContain('Express · inherited from AER-9');
    expect(html).not.toContain('Inherit');
  });

  it('draws a danger Delete button in the footer', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render();

    expect(html).toContain('hatch-btn--danger');
    expect(html).toContain('>Delete<');
  });

  it('drops "New tab" and keeps "Open the issue" when standalone', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: true, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render();

    expect(html).not.toContain('New tab');
    expect(html).toContain('Open the issue');
  });

  it('drops the footer Close button but keeps the X', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render();

    expect(html).not.toContain('>Close<');
    expect(html).toContain('aria-label="Close"');
    expect(html).toContain('>Delete<');
    expect(html).toContain('Open the issue');
  });

  it('hands Modal its own onClose, which Escape and the X both call', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });
    const onClose = vi.fn();

    render(onClose);
    recorded.props?.onClose();

    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('shows the reason a ticket was finished with no code', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render(noop, { noCode: 'the setting was already right' });

    expect(html).toContain('Finished with no code: the setting was already right');
  });

  it('says a marked card waits for its design, and says nothing on an unmarked one', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const daysAgo = (days: number) => new Date(Date.now() - days * 86_400_000).toISOString();

    const marked = render(noop, { design: true, designedAt: daysAgo(3), designDoneAt: null });
    expect(marked).toContain('hatch-peek-design');
    expect(marked).toContain('Marked for design 3 days ago');

    const designed = render(noop, { design: true, designedAt: daysAgo(3), designDoneAt: daysAgo(1) });
    expect(designed).toContain('hatch-peek-design');
    expect(designed).toContain('Designed 1 day ago');
    expect(designed).not.toContain('Marked for design');

    expect(render(noop, { design: false })).not.toContain('hatch-peek-design');
    expect(render()).not.toContain('hatch-peek-design');
  });

  it('wears the trunk-fix mark, with the same title as the card, when a failing trunk names the issue', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render(noop, { trunkFix: [{ canonical: 'github.com/o/r', trunk: 'main', sha: 'abc', since: null, checks: ['api', 'CI'] }] });

    expect(html).toContain('hatch-card-trunkfix');
    expect(html).toContain('title="Fixes the trunk - main is failing (api, CI)"');
  });

  it('wears no trunk-fix mark when no trunk names the issue', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    expect(render(noop, { trunkFix: null })).not.toContain('hatch-card-trunkfix');
  });

  it('shows no no-code row on a ticket that was not declared finished with no code', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render();

    expect(html).not.toContain('Finished with no code');
  });

  it('draws nothing for open questions on a card with none', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render(noop, { openQuestions: 0 });

    // Description's own Loading line is still there; only one of them.
    expect(html.split('Loading…')).toHaveLength(2);
    expect(html).not.toContain('hatch-waiting');
  });

  it('draws a plain status pill and no Delete when it has no way to move or delete', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = renderToStaticMarkup(
      <MemoryRouter>
        <IssuePeek
          card={card()}
          status={status()}
          statuses={[status()]}
          directory={null}
          onExpedited={noop}
          onClose={noop}
        />
      </MemoryRouter>,
    );

    expect(html).toContain('hatch-status-pill');
    expect(html).toContain('To Do');
    expect(html).not.toContain('Delete');
    expect(html).not.toContain('hatch-btn--danger');
    // The picker's caret is a button; the pill is not.
    expect(html).not.toContain('aria-expanded');
    expect(html).toContain('Open the issue');
  });

  it('shows the open questions loading before the fetch answers', () => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

    const html = render(noop, { openQuestions: 1 });

    // Two "Loading…" lines: the questions fetch and the description fetch,
    // both still out on the render React does before either promise settles.
    expect(html.split('Loading…')).toHaveLength(3);
  });
});

const stubWindow = () =>
  vi.stubGlobal('window', {
    matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
    navigator: {},
    location: { pathname: '/' },
  });

describe('IssuePeek human work below', () => {
  const below = (n: number) =>
    Array.from({ length: n }, (_, i) => card({ key: `AER-${i + 10}`, title: `Person task ${i + 10}`, humanWork: 'human' }));

  it('lists the cards first, before the title and the meta row', () => {
    stubWindow();
    const html = render(noop, {}, below(2));
    expect(html).toContain('Human work ready below');
    expect(html).toContain('href="/issues/AER-10"');
    expect(html).toContain('href="/issues/AER-11"');
    const at = html.indexOf('hatch-humanbelow');
    expect(at).toBeGreaterThan(-1);
    expect(at).toBeLessThan(html.indexOf('hatch-peek-title'));
    expect(at).toBeLessThan(html.indexOf('hatch-peek-meta'));
  });

  it('draws no heading when there is none beneath', () => {
    stubWindow();
    expect(render()).not.toContain('Human work ready below');
    expect(render(noop, {}, [])).not.toContain('Human work ready below');
  });

  it('folds past five into a line to the peeked card', () => {
    stubWindow();
    const html = render(noop, {}, below(6));
    expect(html).toContain('and 1 more');
    expect(html).toContain('href="/issues/AER-1"');
  });
});

describe('IssuePeek, the Ready or Blocked strip', () => {
  const blocked = { ready: false, startsAt: null, waitsOn: ['AER-7'], waitsOnFrom: null, waitsOnBeyondScope: false };

  it('leads a blocked human card, before the human work below and the title', () => {
    stubWindow();
    const html = render(noop, { humanWork: 'human', humanWorkState: blocked }, [
      card({ key: 'AER-10', humanWork: 'human' }),
    ]);
    const at = html.indexOf('hatch-humanstate');
    expect(at).toBeGreaterThan(-1);
    expect(html).toContain('hatch-humanstate--blocked hatch-humanstate--compact');
    expect(html).toContain('Waits on 1 ticket that is not done.');
    expect(at).toBeLessThan(html.indexOf('hatch-humanbelow'));
    expect(at).toBeLessThan(html.indexOf('hatch-peek-title'));
    // The page's own Depends on section is not in a dialog to go to.
    expect(html).not.toContain('#depends-on');
  });

  it('draws none on an agent card', () => {
    stubWindow();
    expect(render(noop, { humanWork: 'agent', humanWorkState: null })).not.toContain('hatch-humanstate');
  });
});

describe('IssuePeek, parked', () => {
  const parked = { pause: 'own' as const, from: null, since: new Date(Date.now() - 12 * 86_400_000).toISOString(), by: 'Cass Nebula' };

  const stubWindow = () =>
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });

  it('says why under the title, and what brings it back', () => {
    stubWindow();
    const html = render(noop, { parked });

    expect(html).toContain('hatch-parked-line');
    expect(html).toContain('Parked 12 days ago by Cass Nebula. Set its priority to bring it back.');
    expect(html.indexOf('hatch-peek-title')).toBeLessThan(html.indexOf('hatch-parked-line'));
  });

  it('names what it waits for, linked, and held to one line', () => {
    stubWindow();
    const html = render(noop, {
      parked: { ...parked, waitsFor: { issueKey: 'AER-40', body: 'Has the payments provider approved our account?' } },
    });

    expect(html).toContain('Waiting for:');
    expect(html).toContain('<a href="/issues/AER-40" data-discover="true">Has the payments provider approved our account?</a>');
    expect(html).toContain('hatch-parked-waits-clamped');
  });

  it('draws the look-again control under the line of a ticket whose own pause waits for a question', () => {
    stubWindow();
    const own = { ...parked, waitsFor: { issueKey: 'AER-40', body: 'Is it approved?' } };

    expect(render(noop, { parked: own })).toContain('type="date"');
    expect(render(noop, { parked: { ...own, lookAgainOn: '2027-03-03' } })).toContain('Look again on 3 March.');
    expect(render(noop, { parked })).not.toContain('type="date"');
    const epics = { ...parked, pause: 'ancestor' as const, from: 'AER-9', lookAgainOn: '2027-03-03' };
    expect(render(noop, { parked: epics })).not.toContain('type="date"');
  });

  it("keeps the server's answer over the card's own and shows a refusal under the control, read from its source", () => {
    const source = readFileSync(new URL('./IssuePeek.tsx', import.meta.url), 'utf8');

    expect(source).toContain('{ ...card, parked: asked.parked }');
    expect(source).toContain('parked: issue.parked ?? null');
    expect(source).toContain('{asked.lookAgainError && <p className="text-danger">');
    expect(source).toContain('setAsked((prev) => ({ ...prev, parked: undefined }))');
  });

  it('draws no line for a ticket that is not parked', () => {
    stubWindow();
    expect(render(noop, { parked: null })).not.toContain('hatch-parked-line');
    expect(render()).not.toContain('hatch-parked-line');
  });
});

describe('IssuePeek, Split', () => {
  const peek = (over: Partial<IssueCard>) => {
    vi.stubGlobal('window', {
      matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
      navigator: {},
      location: { pathname: '/' },
    });
    return renderToStaticMarkup(
      <MemoryRouter>
        <IssuePeek card={card(over)} status={status()} statuses={[status()]} directory={null} onExpedited={noop} onSplit={noop} onClose={noop} />
      </MemoryRouter>,
    );
  };

  it('is on a card with nothing under it, and not on one with a child', () => {
    expect(peek({})).toContain('>Split</button>');
    expect(peek({ hasChildren: true })).not.toContain('>Split</button>');
    expect(peek({ hasChildren: true, type: 'epic' })).toContain('>Split</button>');
  });
});
