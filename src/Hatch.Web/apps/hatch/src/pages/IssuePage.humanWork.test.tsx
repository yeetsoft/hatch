import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { Progress } from './IssuePage';
import type { ChildRollup, HumanWork, IssueCard, IssueRollup, IssueType, Status } from '../types';

/* No DOM runner, the same reason IssuePage.passes.test.tsx gives. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

/* An ambition draws a ChildComposer, which needs a confirmations context this
   test has no reason to build. */
vi.mock('../components/ChildComposer', () => ({ ChildComposer: () => null }));

const TODO = 1;
const DONE = 3;
const SHELVED = 5;

const status = (id: number, name: string, over: Partial<Status>): Status => ({
  id,
  name,
  sortOrder: id,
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
  color: '#888888',
  ...over,
});

const statuses: Status[] = [
  status(TODO, 'To Do', {}),
  status(DONE, 'Done', { isTerminal: true }),
  status(SHELVED, 'Deferred', { isDeferred: true }),
];

const card = (key: string, statusId: number, parentKey: string | null, humanWork: HumanWork = 'agent'): IssueCard => ({
  key,
  projectKey: 'AER',
  type: 'task',
  title: `${key} title`,
  statusId,
  rank: 1024,
  parentKey,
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
  humanWork,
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
});

const row = (issue: IssueCard): ChildRollup => ({
  issue,
  isLeaf: true,
  rollup: { leaves: 1, done: 0, waiting: 0, slices: [] },
});

/** The page's Progress section for `parentKey`, drawing `children` as its rows
    and reading the whole `cards` list for what lies beneath them. */
const render = (parentKey: string, parentType: IssueType, beneath: IssueCard[]): string => {
  // The board holds the issue itself, which is where the climb from below ends.
  const cards = [card(parentKey, TODO, null), ...beneath];
  const children = cards.filter((c) => c.parentKey === parentKey).map(row);
  const rollup: IssueRollup = {
    key: parentKey,
    rollup: { leaves: children.length, done: 0, waiting: 0, slices: [] },
    children,
  };
  return renderToStaticMarkup(
    <MemoryRouter>
      <Progress
        rollup={rollup}
        error={null}
        statuses={statuses}
        cards={cards}
        next={null}
        hasChildren
        projectId={1}
        project={null}
        parentKey={parentKey}
        parentType={parentType}
        onFiled={() => {}}
      />
    </MemoryRouter>,
  );
};

const chips = (html: string) => [...html.matchAll(/<span class="hatch-human-chip"[^>]*>([^<]*)<\/span>/g)].map((m) => m[1]);
const marked = (html: string) => html.includes('hatch-issue-section--human');
const rows = (html: string) => (html.match(/hatch-progress-row--human/g) ?? []).length;

describe('Progress: the way to human work', () => {
  const under = (taskStatus: number, humanWork: HumanWork = 'human') => [
    card('S', TODO, 'E'),
    card('T', taskStatus, 'S', humanWork),
  ];

  it('marks the section and says so when human work waits two levels down', () => {
    const html = render('E', 'epic', under(TODO));
    expect(marked(html)).toBe(true);
    expect(html).toContain('human work below');
    expect(html).toContain('Progress');
  });

  it.each([
    ['done', DONE, 'human'],
    ['deferred', SHELVED, 'human'],
    ['local', TODO, 'local'],
  ] as const)('marks nothing once that work is %s', (_name, statusId, humanWork) => {
    const html = render('E', 'epic', under(statusId, humanWork));
    expect(marked(html)).toBe(false);
    expect(html).not.toContain('human work');
    expect(rows(html)).toBe(0);
  });

  it('marks an ambition\'s Epics section the same way', () => {
    const html = render('A', 'ambition', [card('E', TODO, 'A'), card('T', TODO, 'E', 'human')]);
    expect(marked(html)).toBe(true);
    expect(html).toContain('Epics');
    expect(html).toContain('human work below');
  });

  it('gives a child that is open human work the chip "human work"', () => {
    const html = render('S', 'story', [card('T', TODO, 'S', 'human')]);
    expect(chips(html)).toEqual(['human work']);
    expect(rows(html)).toBe(1);
  });

  it('gives its agent parent the chip "human work below", and leaves a sibling plain', () => {
    const html = render('E', 'epic', [card('S', TODO, 'E'), card('P', TODO, 'E'), card('T', TODO, 'S', 'human')]);
    expect(chips(html)).toEqual(['human work below']);
    expect(rows(html)).toBe(1);
  });

  it('says "human work" alone for a human row with human work beneath it', () => {
    const html = render('E', 'epic', [card('S', TODO, 'E', 'human'), card('T', TODO, 'S', 'human')]);
    expect(chips(html)).toEqual(['human work']);
  });

  it('marks a Done story over an open human task', () => {
    const html = render('E', 'epic', [card('S', DONE, 'E'), card('T', TODO, 'S', 'human')]);
    expect(chips(html)).toEqual(['human work below']);
    expect(marked(html)).toBe(true);
  });

  it('leaves a done human child unmarked', () => {
    const html = render('S', 'story', [card('T', DONE, 'S', 'human')]);
    expect(chips(html)).toEqual([]);
    expect(rows(html)).toBe(0);
  });
});

describe('Progress: the jump target', () => {
  it('carries the id the page\'s "and N more" line jumps to', () => {
    expect(render('E', 'epic', [card('T', TODO, 'E', 'human')])).toContain('id="progress"');
  });
});
