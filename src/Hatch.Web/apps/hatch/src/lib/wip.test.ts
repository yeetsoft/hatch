import { describe, expect, it } from 'vitest';
import {
  agentFilesBlocked,
  implementationBlocked,
  limitDraft,
  limitRequest,
  mergesPullRequestBlocked,
  meterText,
  parkedHidden,
  parkedWords,
  plural,
  sliceWords,
  preview,
  protectedBlocked,
  runs,
  tightest,
  tightness,
  toggled,
  wipBlocked,
  wipLimitDraft,
  wipLimitRequest,
} from './wip';
import { boardColumns } from './columns';
import type { IssueCard, Status, Wip, WipSection, WipSlice, WipSliceSetting } from '../types';

const status = (id: number, over: Partial<Status> = {}): Status => ({
  id,
  name: `Column ${id}`,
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
  color: '#336699',
  ...over,
});

const TODO = status(1);
const DOING = status(2);
const REVIEW = status(3);
const DONE = status(4, { isTerminal: true });
const SHELVED = status(5, { isDeferred: true });

const STATUSES = [TODO, DOING, REVIEW, DONE, SHELVED];

const sliceSetting = (over: Partial<WipSliceSetting> = {}): WipSliceSetting => ({
  types: ['story', 'bug'],
  limit: null,
  perRunner: null,
  runners: null,
  ...over,
});

const section = (over: Partial<WipSection> = {}): WipSection => ({
  statusIds: [],
  slices: [sliceSetting(), sliceSetting({ types: ['epic'] })],
  ...over,
});

const wipSlice = (over: Partial<WipSlice> = {}): WipSlice => ({
  types: ['story', 'bug'],
  limit: 5,
  perRunner: null,
  runners: null,
  load: 3,
  claimedInbound: 0,
  parked: 0,
  parkedIssues: [],
  ...over,
});

const wip = (over: Partial<Wip> = {}): Wip => ({
  statusIds: [],
  slices: [wipSlice(), wipSlice({ types: ['epic'], limit: null, load: 0 })],
  ...over,
});

const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'AER-1',
  projectKey: 'AER',
  type: 'story',
  title: 'A card',
  statusId: TODO.id,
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

describe('wipBlocked', () => {
  it('is null for an ordinary column', () => {
    expect(wipBlocked(TODO)).toBeNull();
  });

  it('names why a deferred column is blocked', () => {
    expect(wipBlocked(SHELVED)).toContain('shelved work');
  });

  it('names why a done column is blocked', () => {
    expect(wipBlocked(DONE)).toContain('shipped work');
  });
});

describe('agentFilesBlocked', () => {
  it('is null for an ordinary column', () => {
    expect(agentFilesBlocked(TODO)).toBeNull();
  });

  it('names why a deferred column is blocked', () => {
    expect(agentFilesBlocked(SHELVED)).toContain('shelved work');
  });

  it('names why a done column is blocked', () => {
    expect(agentFilesBlocked(DONE)).toContain('shipped work');
  });
});

describe('implementationBlocked', () => {
  it('is null for an ordinary column', () => {
    expect(implementationBlocked(TODO)).toBeNull();
  });

  it('names why a deferred column is blocked', () => {
    expect(implementationBlocked(SHELVED)).toContain('shelved work');
  });

  it('names why a done column is blocked', () => {
    expect(implementationBlocked(DONE)).toContain('shipped work');
  });
});

describe('protectedBlocked', () => {
  it('is null for an ordinary column', () => {
    expect(protectedBlocked(TODO)).toBeNull();
  });

  it('names why a deferred column is blocked', () => {
    expect(protectedBlocked(SHELVED)).toContain('shelved work');
  });

  it('names why a done column is blocked', () => {
    expect(protectedBlocked(DONE)).toContain('shipped work');
  });
});

describe('mergesPullRequestBlocked', () => {
  it('names why an ordinary but unprotected column is blocked', () => {
    expect(mergesPullRequestBlocked(TODO)).toBe('Tick Protected first');
  });

  it('is null for an ordinary, protected column', () => {
    expect(mergesPullRequestBlocked({ ...TODO, isProtected: true })).toBeNull();
  });

  it('names why a deferred column is blocked even when protected', () => {
    expect(mergesPullRequestBlocked({ ...SHELVED, isProtected: true })).toContain('shelved work');
  });

  it('names why a done column is blocked even when protected', () => {
    expect(mergesPullRequestBlocked({ ...DONE, isProtected: true })).toContain('shipped work');
  });
});

describe('toggled', () => {
  it('adds a column, in board order', () => {
    const held = section({ statusIds: [DOING.id] });

    expect(toggled(held, STATUSES, REVIEW.id, true)).toEqual([DOING.id, REVIEW.id]);
  });

  it('adds a column ahead of ones already held, in board order rather than append order', () => {
    const held = section({ statusIds: [REVIEW.id] });

    expect(toggled(held, STATUSES, DOING.id, true)).toEqual([DOING.id, REVIEW.id]);
  });

  it('removes a column', () => {
    const held = section({ statusIds: [DOING.id, REVIEW.id] });

    expect(toggled(held, STATUSES, DOING.id, false)).toEqual([REVIEW.id]);
  });

  it('unticking a column not held changes nothing', () => {
    const held = section({ statusIds: [DOING.id] });

    expect(toggled(held, STATUSES, REVIEW.id, false)).toEqual([DOING.id]);
  });
});

describe('the limit field', () => {
  it('shows no limit as a blank box', () => {
    expect(limitDraft(sliceSetting({ limit: null }))).toBe('');
  });

  it('shows a held limit as its number', () => {
    expect(limitDraft(sliceSetting({ limit: 5 }))).toBe('5');
  });

  it('shows a multiple as 3x, not what it comes to', () => {
    expect(limitDraft(sliceSetting({ limit: 30, perRunner: 3, runners: 10 }))).toBe('3x');
  });

  it('trims the field for the wire', () => {
    expect(limitRequest(' 5 ')).toBe('5');
  });

  it('a blank field clears the limit', () => {
    expect(limitRequest('  ')).toBe('');
  });
});

describe("an epic's stories-at-once field", () => {
  it('shows no limit as a blank box', () => {
    expect(wipLimitDraft(null)).toBe('');
  });

  it('shows a held limit as its number', () => {
    expect(wipLimitDraft(3)).toBe('3');
  });

  it('trims the field for the wire', () => {
    expect(wipLimitRequest(' 3 ')).toBe('3');
  });

  it('a blank field clears the limit back to the default', () => {
    expect(wipLimitRequest('  ')).toBe('');
  });
});

describe('sliceWords', () => {
  it('names the work tickets beside stories and bugs', () => {
    expect(sliceWords(['story', 'bug'])).toBe('stories, bugs, and work tickets');
  });

  it('names work tickets with children beside epics', () => {
    expect(sliceWords(['epic'])).toBe('epics and work tickets with children');
  });

  it('names the work tickets beside stories alone', () => {
    expect(sliceWords(['story'])).toBe('stories and work tickets');
  });

  it('reads any other list as plural does', () => {
    expect(sliceWords(['bug', 'task'])).toBe('bugs and tasks');
    expect(sliceWords([])).toBe('issues');
  });
});

describe('plural', () => {
  it('reads a single type as its plural', () => {
    expect(plural(['story'])).toBe('stories');
  });

  it('joins two types with and', () => {
    expect(plural(['story', 'bug'])).toBe('stories and bugs');
  });

  it('reads epic as epics', () => {
    expect(plural(['epic'])).toBe('epics');
  });

  it('joins three or more with an Oxford comma', () => {
    expect(plural(['story', 'bug', 'task'])).toBe('stories, bugs, and tasks');
  });
});

describe('runs', () => {
  it('is one run for adjacent WIP columns', () => {
    expect(
      runs([TODO, DOING, REVIEW, DONE], wip({ statusIds: [DOING.id, REVIEW.id], slices: [wipSlice()] })),
    ).toEqual([{ start: 1, statusIds: [DOING.id, REVIEW.id] }]);
  });

  it('splits into two runs around a column outside the section', () => {
    const BLOCKED = status(6);
    expect(
      runs(
        [TODO, DOING, BLOCKED, REVIEW, DONE],
        wip({ statusIds: [DOING.id, REVIEW.id], slices: [wipSlice()] }),
      ),
    ).toEqual([
      { start: 1, statusIds: [DOING.id] },
      { start: 3, statusIds: [REVIEW.id] },
    ]);
  });

  it('is not split by a deferred column that boardColumns has already dropped', () => {
    const drawn = boardColumns([TODO, DOING, SHELVED, REVIEW, DONE]);
    expect(runs(drawn, wip({ statusIds: [DOING.id, REVIEW.id], slices: [wipSlice()] }))).toEqual([
      { start: 1, statusIds: [DOING.id, REVIEW.id] },
    ]);
  });

  it('ignores a WIP id that is not among the drawn columns', () => {
    expect(
      runs([TODO, DOING], wip({ statusIds: [DOING.id, REVIEW.id], slices: [wipSlice()] })),
    ).toEqual([{ start: 1, statusIds: [DOING.id] }]);
  });

  it('is empty for no section', () => {
    expect(runs([TODO, DOING], null)).toEqual([]);
  });

  it('is empty when no slice has a limit', () => {
    expect(
      runs([TODO, DOING], wip({ statusIds: [DOING.id], slices: [wipSlice({ limit: null }), wipSlice({ limit: null })] })),
    ).toEqual([]);
  });
});

describe('tightness', () => {
  it('is room with two or more left', () => {
    expect(tightness(3, 5)).toBe('room');
  });

  it('is tight with one left', () => {
    expect(tightness(4, 5)).toBe('tight');
  });

  it('is full at the limit', () => {
    expect(tightness(5, 5)).toBe('full');
  });

  it('is over above the limit', () => {
    expect(tightness(6, 5)).toBe('over');
  });

  it('is tight with a limit of one and nothing in it yet', () => {
    expect(tightness(0, 1)).toBe('tight');
  });

  it('is room with a limit of two and nothing in it yet', () => {
    expect(tightness(0, 2)).toBe('room');
  });
});

describe('tightest', () => {
  it('is null when no slice has a limit', () => {
    const w = wip({ slices: [wipSlice({ limit: null }), wipSlice({ types: ['epic'], limit: null })] });
    expect(tightest(w, [0, 0])).toBeNull();
  });

  it('reads the one limited slice when the other has none', () => {
    const w = wip({ slices: [wipSlice({ limit: 5 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(tightest(w, [5, 0])).toBe('full');
  });

  it('is the tighter of two limited slices', () => {
    const w = wip({ slices: [wipSlice({ limit: 5 }), wipSlice({ types: ['epic'], limit: 2 })] });
    expect(tightest(w, [3, 2])).toBe('full');
  });

  it('is not loosened by a roomier slice', () => {
    const w = wip({ slices: [wipSlice({ limit: 5 }), wipSlice({ types: ['epic'], limit: 2 })] });
    expect(tightest(w, [3, 0])).toBe('room');
  });
});

describe('preview', () => {
  it('adds one to the story-and-bug slice for a story from outside the section', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: null, load: 0 })] });
    expect(preview(w, card({ type: 'story', statusId: TODO.id }))).toEqual([4, 0]);
  });

  it('adds one to the story-and-bug slice for a bug from outside the section', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: null, load: 0 })] });
    expect(preview(w, card({ type: 'bug', statusId: TODO.id }))).toEqual([4, 0]);
  });

  it('adds one to the epic slice alone for an epic from outside the section', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(preview(w, card({ type: 'epic', statusId: TODO.id }))).toEqual([3, 2]);
  });

  it('adds one to the epic slice for a work ticket with children', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(preview(w, card({ type: 'work', statusId: TODO.id, hasChildren: true }))).toEqual([3, 2]);
  });

  it('adds one to the story-and-bug slice for a work ticket with none', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(preview(w, card({ type: 'work', statusId: TODO.id, hasChildren: false }))).toEqual([4, 1]);
    expect(preview(w, card({ type: 'work', statusId: TODO.id }))).toEqual([4, 1]);
  });

  it('changes nothing for a task', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(preview(w, card({ type: 'task', statusId: TODO.id }))).toEqual([3, 1]);
  });

  it('changes nothing for a card already inside the section', () => {
    const w = wip({ statusIds: [DOING.id], slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(preview(w, card({ type: 'story', statusId: DOING.id }))).toEqual([3, 1]);
  });

  it('changes nothing with no card', () => {
    const w = wip({ slices: [wipSlice({ load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(preview(w, null)).toEqual([3, 1]);
  });
});

describe('meterText', () => {
  it('reads the load against the limit', () => {
    const w = wip({ slices: [wipSlice({ limit: 5 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [3, 0])).toBe('WIP 3 of 5');
  });

  it('names full at the limit', () => {
    const w = wip({ slices: [wipSlice({ limit: 5 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [5, 0])).toBe('WIP 5 of 5 · full');
  });

  it('names over above the limit', () => {
    const w = wip({ slices: [wipSlice({ limit: 5 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [6, 0])).toBe('WIP 6 of 5 · over');
  });

  it('says what is on the way in', () => {
    const w = wip({ slices: [wipSlice({ limit: 5, claimedInbound: 1 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [3, 0])).toBe('WIP 3 of 5 (1 on the way)');
  });

  it('puts what is on the way in before the over wording', () => {
    const w = wip({ slices: [wipSlice({ limit: 5, claimedInbound: 1 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [6, 0])).toBe('WIP 6 of 5 (1 on the way) · over');
  });

  it('reads both slices, the epic one prefixed with its types', () => {
    const w = wip({ slices: [wipSlice({ limit: 5, load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(meterText(w, [3, 1])).toBe('WIP 3 of 5 · epics and work tickets with children 1 of 2');
  });

  it('reads the epic slice alone, still prefixed, when only it has a limit', () => {
    const w = wip({ slices: [wipSlice({ limit: null, load: 3 }), wipSlice({ types: ['epic'], limit: 2, load: 1 })] });
    expect(meterText(w, [3, 1])).toBe('WIP epics and work tickets with children 1 of 2');
  });

  it('says how a multiple was reached, alone', () => {
    const w = wip({ slices: [wipSlice({ limit: 30, perRunner: 3, runners: 10 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [24, 0])).toBe('WIP 24 of 30 (3 × 10 runners)');
  });

  it('puts the multiple before what is on the way, in one pair of parentheses', () => {
    const w = wip({ slices: [wipSlice({ limit: 30, perRunner: 3, runners: 10, claimedInbound: 2 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [24, 0])).toBe('WIP 24 of 30 (3 × 10 runners, 2 on the way)');
  });

  it('says one runner in the singular', () => {
    const w = wip({ slices: [wipSlice({ limit: 3, perRunner: 3, runners: 1 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [1, 0])).toBe('WIP 1 of 3 (3 × 1 runner)');
  });

  it('says 0 runners where none count', () => {
    const w = wip({ slices: [wipSlice({ limit: 3, perRunner: 3, runners: 0 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [1, 0])).toBe('WIP 1 of 3 (3 × 0 runners)');
  });

  it('joins what is parked alongside what is on the way', () => {
    const w = wip({ slices: [wipSlice({ limit: 5, claimedInbound: 1, parked: 8 }), wipSlice({ types: ['epic'], limit: null })] });
    expect(meterText(w, [3, 0])).toBe('WIP 3 of 5 (1 on the way, 8 exempt)');
  });
});

describe('parkedWords', () => {
  it('says nothing where neither half applies', () => {
    expect(parkedWords(wipSlice({ claimedInbound: 0, parked: 0 }))).toBeNull();
  });

  it('names the parked half alone', () => {
    expect(parkedWords(wipSlice({ claimedInbound: 0, parked: 8 }))).toBe('8 exempt');
  });

  it('joins both halves, on the way first', () => {
    expect(parkedWords(wipSlice({ claimedInbound: 1, parked: 8 }))).toBe('1 on the way, 8 exempt');
  });
});

describe('parkedHidden', () => {
  it('is zero where every parked issue is named', () => {
    expect(parkedHidden(wipSlice({ parked: 2, parkedIssues: [{ key: 'AER-1', title: 'A', why: 'human' }, { key: 'AER-2', title: 'B', why: 'human' }] }))).toBe(0);
  });

  it('counts the ones past what is named', () => {
    expect(parkedHidden(wipSlice({ parked: 8, parkedIssues: [{ key: 'AER-1', title: 'A', why: 'human' }] }))).toBe(7);
  });

  it('never goes negative', () => {
    expect(parkedHidden(wipSlice({ parked: 0, parkedIssues: [] }))).toBe(0);
  });
});

describe('a section with no counted column, carrying only decisions', () => {
  // What the board serves where no column is flagged WIP but a project has a
  // decisions limit: BoardPage reads these functions and draws a band
  // only from what they return.
  const bare = wip({
    statusIds: [],
    slices: [wipSlice({ limit: null, load: 0 }), wipSlice({ types: ['epic'], limit: null, load: 0 })],
    projects: [{ projectKey: 'AER', owed: 3, limit: 2, questions: ['AER-1', 'AER-1'], pullRequests: ['AER-4'] }],
  });

  it('draws no band, no lit column and no tint', () => {
    expect(runs([TODO, DOING, REVIEW, DONE], bare)).toEqual([]);
    expect(tightest(bare, preview(bare, null))).toBeNull();
  });

  it('draws no tint for a card dragged across it', () => {
    // preview counts the card against a slice, but a slice with no limit never tints.
    expect(tightest(bare, preview(bare, card({ statusId: TODO.id })))).toBeNull();
  });
});
