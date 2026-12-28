import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { Progress } from './IssuePage';
import type { ChildBulk, ChildMoves } from './IssuePage';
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
  bulk?: ChildBulk,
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
        bulk={bulk}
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


const epic = [
  card('AER-2', TODO, 'AER-1'), // a story with tasks
  card('AER-3', DONE, 'AER-2'),
  card('AER-4', TODO, 'AER-2'),
  card('AER-5', DONE, 'AER-1'), // a leaf
  card('AER-6', TODO, 'AER-1'), // a leaf
];

const bulk = (over: Partial<ChildBulk> = {}): ChildBulk => ({
  selecting: true,
  onSelecting: () => {},
  ticked: new Set(),
  onTicked: () => {},
  onMove: () => {},
  outcome: null,
  ...over,
});

const bulkPill = (html: string) => /<button[^>]*aria-label="Move the ticked children"[^>]*>/.exec(html)?.[0] ?? '';
const ticks = (html: string) => [...html.matchAll(/<input[^>]*type="checkbox"[^>]*>/g)].map((m) => m[0]);
const select = (html: string) => /<button[^>]*>Select<\/button>/.exec(html)?.[0] ?? '';

describe('Select in the Progress section', () => {
  it('draws no Select button when nothing is filed under the issue', () => {
    const html = render('AER-1', 'epic', [], moves(), [], bulk());
    expect(select(html)).toBe('');
    expect(html).not.toContain('Tick every child');
  });

  it('draws no Select button when the section is read-only', () => {
    expect(select(render('AER-1', 'epic', epic, undefined, [], bulk()))).toBe('');
    expect(select(render('AER-1', 'epic', epic, moves(), []))).toBe('');
  });

  it('draws Select unpressed, with no ticks and no line, while it is off', () => {
    const html = render('AER-1', 'epic', epic, moves(), [], bulk({ selecting: false }));
    expect(select(html)).toContain('aria-pressed="false"');
    expect(ticks(html)).toEqual([]);
    expect(html).not.toContain('ticked');
  });

  it('draws a tick on every row, the head tick, the count and the pill while it is on', () => {
    const html = render('AER-1', 'epic', epic, moves(), ['AER-2'], bulk());
    expect(select(html)).toContain('aria-pressed="true"');
    const labels = ticks(html).map((t) => /aria-label="([^"]*)"/.exec(t)?.[1]);
    expect(labels).toEqual(['Tick every child', 'Include AER-2', 'Include AER-5', 'Include AER-6']);
    expect(ticks(html).every((t) => !t.includes('checked'))).toBe(true);
    expect(html).toContain('0 ticked');
    expect(bulkPill(html)).not.toBe('');
  });

  it('draws the head tick clear, mixed and all as the ticked count reads', () => {
    const head = (keys: string[]) => ticks(render('AER-1', 'epic', epic, moves(), [], bulk({ ticked: new Set(keys) })))[0];
    expect(head([])).not.toContain('checked');
    // Mixed is drawn unchecked: `indeterminate` is set on the element after it mounts.
    expect(head(['AER-2'])).not.toContain('checked');
    expect(head(['AER-2', 'AER-5', 'AER-6'])).toContain('checked');
  });

  it('ticks the rows asked for and counts only the listed ones', () => {
    const html = render('AER-1', 'epic', epic, moves(), [], bulk({ ticked: new Set(['AER-5', 'AER-99']) }));
    expect(html).toContain('1 ticked');
    const row = ticks(html).filter((t) => t.includes('checked'));
    expect(row).toHaveLength(1);
    expect(row[0]).toContain('Include AER-5');
  });

  it('disables the pill while nothing is ticked, and enables it with ticks', () => {
    expect(bulkPill(render('AER-1', 'epic', epic, moves(), [], bulk()))).toContain('disabled');
    const two = bulk({ ticked: new Set(['AER-5', 'AER-6']) });
    const html = render('AER-1', 'epic', epic, moves(), [], two);
    expect(html).toContain('2 ticked');
    expect(bulkPill(html)).not.toContain('disabled');
  });

  it('is the same on an ambition\'s Epics section', () => {
    const html = render('AER-1', 'ambition', epic, moves(), [], bulk({ ticked: new Set(['AER-5']) }));
    expect(html).toContain('Epics');
    expect(html).toContain('1 ticked');
    expect(select(html)).toContain('aria-pressed="true"');
  });

  it('says what the last move did, and each refusal with the server\'s reason', () => {
    const outcome = {
      changed: ['AER-5'],
      unchanged: [],
      failures: [{ key: 'AER-6', reason: 'The section is full' }],
      rekeyed: [],
    };
    const html = render('AER-1', 'epic', epic, moves(), [], bulk({ outcome }));
    expect(html).toContain('1 changed, 1 refused');
    expect(html).toContain('AER-6');
    expect(html).toContain('The section is full');
  });
});
