import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { HumanWorkAtop } from './IssuePage';
import type { HumanWork, IssueCard, Status } from '../types';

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

/** An open human-work card as the server sends it: ready, or waiting on a ticket. */
const ready = (key: string, statusId: number, parentKey: string | null): IssueCard => ({
  ...card(key, statusId, parentKey, 'human'),
  humanWorkState: { ready: true, startsAt: null, waitsOn: [], waitsOnFrom: null, waitsOnBeyondScope: false },
});
const blocked = (key: string, statusId: number, parentKey: string | null): IssueCard => ({
  ...card(key, statusId, parentKey, 'human'),
  humanWorkState: { ready: false, startsAt: null, waitsOn: ['AER-9'], waitsOnFrom: null, waitsOnBeyondScope: false },
});

/** The page's list of human work for issue `E`, over `beneath` and the issue itself. */
const render = (beneath: IssueCard[], scopeKeys: string[] = []): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <HumanWorkAtop cards={[card('E', TODO, null), ...beneath]} statuses={statuses} issueKey="E" scopeKeys={scopeKeys} />
    </MemoryRouter>,
  );

const rowCount = (html: string) => (html.match(/class="hatch-humanbelow-row"/g) ?? []).length;

describe('HumanWorkAtop: the page\'s list of human work', () => {
  const under = (taskStatus: number, humanWork: HumanWork = 'human') => [
    card('S', TODO, 'E'),
    taskStatus === TODO && humanWork === 'human' ? ready('T', TODO, 'S') : card('T', taskStatus, 'S', humanWork),
  ];

  it('lists a human task two levels down, its key linked and its title beside it', () => {
    const html = render(under(TODO));
    expect(html).toContain('Human work ready below');
    expect(html).toContain('href="/issues/T"');
    expect(html).toContain('T title');
    expect(rowCount(html)).toBe(1);
  });

  it('is a plain section that cannot be folded', () => {
    expect(render(under(TODO))).not.toContain('<details');
  });

  it.each([
    ['done', DONE, 'human'],
    ['deferred', SHELVED, 'human'],
    ['local', TODO, 'local'],
  ] as const)('draws nothing once that work is %s', (_name, statusId, humanWork) => {
    expect(render(under(statusId, humanWork))).toBe('');
  });

  it('draws nothing when the human work is all blocked', () => {
    expect(render([blocked('S', TODO, 'E'), blocked('T', TODO, 'S')])).toBe('');
  });

  it('draws nothing when there is no human work', () => {
    expect(render([card('S', TODO, 'E'), card('T', TODO, 'S')])).toBe('');
  });

  it('shows five rows and a line for the rest, linking to the Progress section', () => {
    const tasks = ['A', 'B', 'C', 'D', 'F', 'G'].map((k) => ready(`T${k}`, TODO, 'E'));
    const html = render(tasks);
    expect(rowCount(html)).toBe(6);
    expect(html).toContain('and 1 more');
    expect(html).toContain('href="/issues/E#progress"');
    expect(html).not.toContain('TG title');
  });

  it('keeps the scope in the address before the fragment', () => {
    const tasks = ['A', 'B', 'C', 'D', 'F', 'G'].map((k) => ready(`T${k}`, TODO, 'E'));
    expect(render(tasks, ['AER'])).toContain('href="/issues/E?scope=AER#progress"');
  });
});
