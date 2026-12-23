import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { Progress } from './IssuePage';
import type { ChildMoves } from './IssuePage';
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

const row = (issue: IssueCard, isLeaf = true): ChildRollup => ({
  issue,
  isLeaf,
  rollup: { leaves: isLeaf ? 1 : 2, done: 0, waiting: 0, slices: [{ statusId: issue.statusId, count: isLeaf ? 1 : 2 }] },
});

/** The page's Progress section for `parentKey`, drawing `children` as its rows
    and reading the whole `cards` list for what lies beneath them. */
const render = (
  parentKey: string,
  parentType: IssueType,
  beneath: IssueCard[],
  moves?: ChildMoves,
  parents: string[] = [],
): string => {
  // The board holds the issue itself, which is where the climb from below ends.
  const cards = [card(parentKey, TODO, null), ...beneath];
  const children = cards.filter((c) => c.parentKey === parentKey).map((c) => row(c, !parents.includes(c.key)));
  const rollup: IssueRollup = {
    key: parentKey,
    rollup: { leaves: children.length, done: 0, waiting: 0, slices: [{ statusId: TODO, count: children.length }] },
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
        moves={moves}
      />
    </MemoryRouter>,
  );
};


const moves = (): ChildMoves => ({
  projectsByKey: new Map(),
  moving: new Set(),
  refocus: null,
  onRefocused: () => {},
  onMove: () => {},
  onRemand: () => {},
});

const presses = (html: string) => [...html.matchAll(/<button[^>]*hatch-status-pill-press[^>]*>/g)].map((m) => m[0]);
const label = (button: string) => /aria-label="([^"]*)"/.exec(button)?.[1];

const epic = [
  card('AER-2', TODO, 'AER-1'), // a story with tasks
  card('AER-3', DONE, 'AER-2'),
  card('AER-4', TODO, 'AER-2'),
  card('AER-5', DONE, 'AER-1'), // a leaf
  card('AER-6', TODO, 'AER-1'), // a leaf
];

describe('a Progress row\'s status pill', () => {
  it('is a pressable pill naming the child\'s own column, on a leaf and on a parent', () => {
    const html = render('AER-1', 'epic', epic, moves(), ['AER-2']);
    expect(presses(html).map(label)).toEqual([
      'Status: To Do. Move AER-2',
      'Status: Done. Move AER-5',
      'Status: To Do. Move AER-6',
    ]);
  });

  it('leaves the parent\'s meter drawn beside its pill', () => {
    const html = render('AER-1', 'epic', epic, moves(), ['AER-2']);
    const rowOf = (key: string) => html.split('<li ').find((li) => li.includes(`>${key}</a>`)) ?? '';
    expect(rowOf('AER-2')).toContain('hatch-meter');
    expect(rowOf('AER-2')).toContain('hatch-progress-row--picker');
    expect(rowOf('AER-5')).not.toContain('hatch-progress-row--picker');
    // The section's own meter is still above the list.
    expect(html.indexOf('hatch-meter')).toBeLessThan(html.indexOf('hatch-progress-list'));
  });

  it('is the same on an ambition\'s Epics section', () => {
    const html = render('AER-1', 'ambition', epic, moves(), ['AER-2']);
    expect(html).toContain('Epics');
    expect(presses(html)).toHaveLength(3);
  });

  it('is disabled while that child\'s move is out', () => {
    const busy = { ...moves(), moving: new Set(['AER-5']) };
    const html = render('AER-1', 'epic', epic, busy, ['AER-2']);
    const [, done] = presses(html);
    expect(done).toContain('disabled');
    expect(presses(html)[0]).not.toContain('disabled');
  });

  it('draws no press, and keeps the fixed pill, when the rows carry no moves', () => {
    const html = render('AER-1', 'epic', epic, undefined, ['AER-2']);
    expect(presses(html)).toHaveLength(0);
    expect(html).toContain('hatch-status-pill');
    expect(html).toContain('hatch-meter');
  });
});
