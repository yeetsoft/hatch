import { afterEach, describe, expect, it, vi } from 'vitest';
import { UNASSIGNED, assigneeToken } from './assignee';
import {
  BOARD_CONTRIBUTIONS_STORAGE_KEY,
  BOARD_FILTER_STATE,
  BOARD_PROJECT_STORAGE_KEY,
  BOARD_TYPES_STORAGE_KEY,
  DEFAULT_FILTER,
  DEFAULT_TYPES,
  assigneeFacets,
  filedByFacets,
  matchesCategory,
  filedBySummary,
  filterCards,
  initialProject,
  isFiltering,
  matchesContributions,
  matchesQuery,
  readBoardContributions,
  readBoardFilterState,
  readBoardProject,
  readBoardTypes,
  revealType,
  scrubbedFiledBy,
  scrubbedProject,
  toggleType,
  toggleNeedsPerson,
  typeCounts,
  typesSummary,
  withBoardFilter,
  writeBoardContributions,
  writeBoardProject,
  writeBoardTypes,
} from './filter';
import { ISSUE_TYPES } from '../types';
import type { Assignee, ContributionRecord, IssueCard, QueueEntry } from '../types';

/** A localStorage that holds what it is given, and can be made to throw - the
    same stub phoneBoard.test.ts uses for its storage pair. */
function stubStorage(initial: Record<string, string> = {}, throws = false) {
  const data = { ...initial };
  const storage = {
    getItem: (k: string) => {
      if (throws) throw new Error('blocked');
      return k in data ? data[k] : null;
    },
    setItem: (k: string, v: string) => {
      if (throws) throw new Error('blocked');
      data[k] = v;
    },
  };
  vi.stubGlobal('window', { localStorage: storage });
  return data;
}

afterEach(() => vi.unstubAllGlobals());

const card = (over: Partial<IssueCard> = {}): IssueCard => ({
  key: 'AER-1',
  projectKey: 'AER',
  type: 'task',
  title: 'Renew the wildcard certificate',
  statusId: 1,
  rank: 1024,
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

const person = (name: string, id = `p-${name}`): Assignee => ({ kind: 'person', id, name });
const key = (name: string, id = `k-${name}`): Assignee => ({ kind: 'key', id, name });

/* Every literal filter below is spread onto this rather than written whole, so
   that adding a switch to CardFilter is one edit here and not one per case. */
const filter = (over: Partial<typeof DEFAULT_FILTER> = {}) => ({ ...DEFAULT_FILTER, ...over });

describe('matchesQuery', () => {
  it('matches nothing in particular when nothing was typed', () => {
    expect(matchesQuery(card(), '')).toBe(true);
    expect(matchesQuery(card(), '   ')).toBe(true);
  });

  it('reads a title in any case', () => {
    expect(matchesQuery(card(), 'WILDCARD')).toBe(true);
    expect(matchesQuery(card({ title: 'FEED THE CAT' }), 'cat')).toBe(true);
  });

  it('finds a card by the key somebody pasted in', () => {
    expect(matchesQuery(card({ key: 'OPS-42' }), 'ops-42')).toBe(true);
  });

  it('finds a card by its type and by the parent it hangs under', () => {
    expect(matchesQuery(card({ type: 'bug' }), 'bug')).toBe(true);
    expect(matchesQuery(card({ parentKey: 'AER-9' }), 'aer-9')).toBe(true);
  });

  /* The whole point of splitting on whitespace: nobody remembers the word order
     of a title they wrote three weeks ago. */
  it('takes several terms in any order, and wants all of them', () => {
    expect(matchesQuery(card(), 'certificate renew')).toBe(true);
    expect(matchesQuery(card(), 'renew kitchen')).toBe(false);
  });

  it('says no when a term appears nowhere', () => {
    expect(matchesQuery(card(), 'thermostat')).toBe(false);
  });
});

describe('filterCards', () => {
  const cards = [
    card({ key: 'AER-1', type: 'epic', title: 'The plan' }),
    card({ key: 'AER-2', type: 'bug', title: 'The certificate expired' }),
    card({ key: 'AER-3', type: 'task', title: 'Renew the certificate' }),
  ];

  it('draws the whole board when nothing is filtered', () => {
    expect(filterCards(cards, DEFAULT_FILTER)).toHaveLength(3);
  });

  it('keeps only the chosen types', () => {
    expect(filterCards(cards, filter({ types: ['bug'] })).map((c) => c.key)).toEqual(['AER-2']);
  });

  it('draws nothing for an empty choice of types', () => {
    expect(filterCards(cards, filter({ types: [] }))).toEqual([]);
  });

  it('takes more than one type at a time', () => {
    expect(filterCards(cards, filter({ types: ['bug', 'epic'] })).map((c) => c.key)).toEqual(['AER-1', 'AER-2']);
  });

  it('opens on every type, tasks included', () => {
    expect(filterCards(cards, DEFAULT_FILTER).map((c) => c.key)).toEqual(['AER-1', 'AER-2', 'AER-3']);
  });

  it('hides tasks once they are switched off', () => {
    expect(filterCards(cards, toggleType(DEFAULT_FILTER, 'task')).map((c) => c.key)).toEqual(['AER-1', 'AER-2']);
  });

  it('applies the type filter and the search together', () => {
    expect(filterCards(cards, filter({ types: ['task'], query: 'certificate' })).map((c) => c.key)).toEqual(['AER-3']);
  });

  it('keeps only the cards holding an unanswered question', () => {
    const asked = [...cards, card({ key: 'AER-4', title: 'Retry policy', openQuestions: 2 })];

    expect(filterCards(asked, filter({ needsPerson: true })).map((c) => c.key)).toEqual(['AER-4']);
  });

  /* The switch narrows alongside everything else rather than replacing it, so
     "the bugs that are waiting on me" is one board and not two passes. */
  it('narrows with the type filter rather than instead of it', () => {
    const asked = [
      card({ key: 'AER-4', type: 'bug', openQuestions: 1 }),
      card({ key: 'AER-5', type: 'task', openQuestions: 1 }),
    ];

    expect(filterCards(asked, filter({ needsPerson: true, types: ['bug'] })).map((c) => c.key)).toEqual(['AER-4']);
  });
});

/* Rows by hand, with statusId set on both the card and its row's fromStatus: a
   row for a column the card has left is not read (isBlocked). */
const blockedRow = (c: IssueCard, over: Partial<QueueEntry> = {}): [string, QueueEntry] => [
  c.key,
  {
    issue: { key: c.key },
    fromStatus: { id: c.statusId },
    blocked: 'something else',
    blockedKind: 'other',
    deadlocked: false,
    takers: null,
    ...over,
  } as unknown as QueueEntry,
];

describe('the Needs a person switch', () => {
  const stuck = card({ key: 'AER-1', statusId: 1 });
  const held = card({ key: 'AER-2', statusId: 1 });
  const unread = card({ key: 'AER-3', statusId: 1 });
  const board = [stuck, held, unread];
  const rows = new Map([blockedRow(stuck), blockedRow(held, { blockedKind: 'dependency' })]);
  const keys = (f: ReturnType<typeof filter>, map: ReadonlyMap<string, QueueEntry> | null, cards = board) =>
    filterCards(cards, f, new Map(), map).map((c) => c.key);

  it('draws a card whose queue row is blocked, and hides one held by a dependency', () => {
    expect(keys(filter({ needsPerson: true }), rows)).toEqual(['AER-1']);
  });

  it('draws a card whose queue row wears the person band', () => {
    const asks = new Map([blockedRow(held, { blockedKind: 'person' })]);
    expect(keys(filter({ needsPerson: true }), asks)).toEqual(['AER-2']);
  });

  it('hides the bands a person has nothing to do with', () => {
    for (const blockedKind of ['dependency', 'wip', 'usage', 'turn', 'family', 'working'] as const) {
      const only = new Map([blockedRow(stuck, { blockedKind, takers: null })]);
      expect(keys(filter({ needsPerson: true }), only)).toEqual([]);
    }
  });

  it('waits for the rows to show a queue row, and shows nothing it cannot read', () => {
    expect(keys(filter({ needsPerson: true }), null)).toEqual([]);
  });

  it('ignores the rows when it is off', () => {
    expect(keys(filter(), rows)).toEqual(['AER-1', 'AER-2', 'AER-3']);
    expect(keys(filter(), null)).toEqual(['AER-1', 'AER-2', 'AER-3']);
  });

  it('does not read a row for a column the card has left', () => {
    expect(keys(filter({ needsPerson: true }), new Map([blockedRow({ ...stuck, statusId: 2 })]))).toEqual([]);
  });

  const ready = { ready: true, startsAt: null, waitsOn: [], waitsOnFrom: null, waitsOnBeyondScope: false };
  const waiting = { ...ready, ready: false, waitsOn: ['AER-9'] };

  it('leaves out blocked human work', () => {
    const blocked = card({ key: 'AER-4', humanWork: 'human', humanWorkState: waiting });

    expect(keys(filter({ needsPerson: true }), new Map(), [blocked])).toEqual([]);
  });

  it('shows ready human work at once, with no rows, and not local work', () => {
    const human = card({ key: 'AER-4', humanWork: 'human', humanWorkState: ready });
    const local = card({ key: 'AER-5', humanWork: 'local' });
    const agent = card({ key: 'AER-6', humanWork: 'agent' });

    expect(keys(filter({ needsPerson: true }), null, [human, local, agent])).toEqual(['AER-4']);
    expect(keys(filter({ needsPerson: true }), new Map(), [human, local, agent])).toEqual(['AER-4']);
  });

  it('shows a card holding a question at once, with no rows', () => {
    const asks = card({ key: 'AER-4', openQuestions: 1 });

    expect(keys(filter({ needsPerson: true }), null, [asks, unread])).toEqual(['AER-4']);
  });

  it('narrows with the other clauses rather than instead of them', () => {
    expect(keys(filter({ needsPerson: true, query: 'AER-2' }), rows)).toEqual([]);
  });

  it("draws an epic for its carried story's need, and not when neither has one", () => {
    const epic = card({ key: 'AER-10', type: 'epic' });
    const story = card({ key: 'AER-11', type: 'story', parentKey: 'AER-10' });
    const carried = new Map([['AER-10', [story]]]);
    const on = filter({ needsPerson: true });

    expect(filterCards([epic], on, carried, new Map([blockedRow(story)])).map((c) => c.key)).toEqual(['AER-10']);
    expect(filterCards([epic], on, carried, new Map([blockedRow(story, { blockedKind: 'person' })])).map((c) => c.key)).toEqual([
      'AER-10',
    ]);
    expect(filterCards([epic], on, carried, new Map([blockedRow(story, { blockedKind: 'dependency' })]))).toEqual([]);
  });

  it('draws an epic for a carried story that is ready human work or asks a question', () => {
    const epic = card({ key: 'AER-10', type: 'epic' });
    const on = filter({ needsPerson: true });
    const human = card({ key: 'AER-11', type: 'story', parentKey: 'AER-10', humanWork: 'human', humanWorkState: ready });
    const blocked = { ...human, humanWorkState: waiting };
    const asks = card({ key: 'AER-12', type: 'story', parentKey: 'AER-10', openQuestions: 1 });

    expect(filterCards([epic], on, new Map([['AER-10', [human]]]), null).map((c) => c.key)).toEqual(['AER-10']);
    expect(filterCards([epic], on, new Map([['AER-10', [asks]]]), null).map((c) => c.key)).toEqual(['AER-10']);
    expect(filterCards([epic], on, new Map([['AER-10', [blocked]]]), null)).toEqual([]);
  });

  it('counts as filtering, and Reset and a fresh visit leave it off', () => {
    expect(isFiltering(filter({ needsPerson: true }))).toBe(true);
    expect(DEFAULT_FILTER.needsPerson).toBe(false);
  });
});

describe('toggleNeedsPerson', () => {
  it('flips the switch and leaves the rest of the filter alone', () => {
    const on = toggleNeedsPerson(filter({ types: ['bug'], query: 'cert' }));

    expect(on).toMatchObject({ needsPerson: true, types: ['bug'], query: 'cert' });
    expect(toggleNeedsPerson(on).needsPerson).toBe(false);
  });
});

describe('carried stories', () => {
  const ada = person('Ada');
  const epic = card({ key: 'AER-10', type: 'epic', title: 'Key hygiene' });
  const s1 = card({ key: 'AER-11', type: 'story', title: 'Rotate the keys', assignee: ada, parentKey: 'AER-10' });
  const s2 = card({ key: 'AER-12', type: 'story', title: 'Audit access', openQuestions: 1, parentKey: 'AER-10' });
  const stories = new Map([['AER-10', [s1, s2]]]);
  const keys = (f: ReturnType<typeof filter>, cards = [epic], map = stories) =>
    filterCards(cards, f, map).map((c) => c.key);

  it('finds the epic by a key or the words of a story it carries', () => {
    expect(keys(filter({ query: 'AER-11' }))).toEqual(['AER-10']);
    expect(keys(filter({ query: 'rotate keys' }))).toEqual(['AER-10']);
    expect(keys(filter({ query: 'thermostat' }))).toEqual([]);
  });

  it('is waiting when only a story asks', () => {
    expect(keys(filter({ needsPerson: true }))).toEqual(['AER-10']);
    expect(keys(filter({ needsPerson: true }), [epic], new Map([['AER-10', [s1]]]))).toEqual([]);
  });

  it('belongs to the assignee of a story it carries', () => {
    expect(keys(filter({ assignee: assigneeToken(ada) }))).toEqual(['AER-10']);
    expect(keys(filter({ assignee: assigneeToken(person('Grace')) }))).toEqual([]);
  });

  it('belongs to the filer of a story it carries', () => {
    const filed = new Map([['AER-10', [{ ...s1, createdBy: 'Ada' }, s2]]]);
    expect(keys(filter({ filedBy: ['Ada'] }), [epic], filed)).toEqual(['AER-10']);
    expect(keys(filter({ filedBy: ['Grace'] }), [epic], filed)).toEqual([]);
  });

  it('belongs to the category of a story it carries', () => {
    const bug = new Map([['AER-10', [{ ...s1, category: 'bug' as const }, s2]]]);
    expect(keys(filter({ category: 'bug' }), [epic], bug)).toEqual(['AER-10']);
    expect(keys(filter({ category: 'feature' }), [epic], bug)).toEqual([]);
  });

  it('decides each clause on its own, so two stories can satisfy two clauses', () => {
    expect(keys(filter({ assignee: assigneeToken(ada), needsPerson: true, query: 'audit' }))).toEqual(['AER-10']);
  });

  it("keeps the types and project clauses the epic's own", () => {
    expect(keys(filter({ types: ['story'], query: 'AER-11' }))).toEqual([]);
    expect(keys(filter({ project: 'OTHER', query: 'AER-11' }))).toEqual([]);
  });

  it('does not remove a carried story that is in the cards', () => {
    expect(keys(filter({ query: 'AER-11' }), [epic, s1, s2])).toEqual(['AER-10', 'AER-11']);
  });

  it('behaves as before with an empty or omitted map', () => {
    const board = [epic, s1, s2];
    expect(keys(filter({ query: 'AER-11' }), board, new Map())).toEqual(['AER-11']);
    expect(filterCards(board, filter({ query: 'AER-11' })).map((c) => c.key)).toEqual(['AER-11']);
    expect(filterCards(board, filter({ needsPerson: true })).map((c) => c.key)).toEqual(['AER-12']);
  });
});

describe('isFiltering', () => {
  it('is false at the default, when every type is drawn', () => {
    expect(isFiltering(DEFAULT_FILTER)).toBe(false);
    expect(isFiltering(filter({ query: '  ' }))).toBe(false);
  });

  it('is true once anything is narrowed', () => {
    expect(isFiltering(filter({ types: ['bug'] }))).toBe(true);
    expect(isFiltering(filter({ types: [] }))).toBe(true);
    expect(isFiltering(filter({ query: 'cert' }))).toBe(true);
    expect(isFiltering(filter({ needsPerson: true }))).toBe(true);
    expect(isFiltering(filter({ assignee: UNASSIGNED }))).toBe(true);
    expect(isFiltering(filter({ assignee: assigneeToken(person('Ada')) }))).toBe(true);
    expect(isFiltering(filter({ project: 'AER' }))).toBe(true);
    expect(isFiltering(filter({ category: 'bug' }))).toBe(true);
    expect(isFiltering(filter({ category: '' }))).toBe(false);
    expect(isFiltering(filter({ filedBy: [] }))).toBe(true);
    expect(isFiltering(filter({ filedBy: ['Ada'] }))).toBe(true);
    expect(isFiltering(filter({ filedBy: null }))).toBe(false);
  });
});

describe('the category filter', () => {
  const board = [
    card({ key: 'AER-1', category: 'feature' }),
    card({ key: 'AER-2', category: 'bug' }),
    card({ key: 'AER-3', category: 'none' }),
    card({ key: 'AER-4' }),
    card({ key: 'AER-5', type: 'bug' }),
  ];
  const keys = (category: string) => filterCards(board, filter({ category })).map((c) => c.key);

  it('draws every card for any', () => {
    expect(keys('')).toEqual(['AER-1', 'AER-2', 'AER-3', 'AER-4', 'AER-5']);
  });

  it('keeps the cards of one category, reading an absent one as none', () => {
    expect(keys('feature')).toEqual(['AER-1']);
    expect(keys('bug')).toEqual(['AER-2']);
    expect(keys('none')).toEqual(['AER-3', 'AER-4', 'AER-5']);
  });

  it('reads the card category and not its type', () => {
    expect(matchesCategory(card({ type: 'bug' }), 'bug')).toBe(false);
    expect(matchesCategory(card({ type: 'task', category: 'bug' }), 'bug')).toBe(true);
  });

  it('is off at a fresh visit', () => {
    expect(DEFAULT_FILTER.category).toBe('');
  });
});

describe('the filed by facet', () => {
  const board = [
    card({ key: 'AER-1', createdBy: 'zoe' }),
    card({ key: 'AER-2', createdBy: 'Ada' }),
    card({ key: 'AER-3', createdBy: 'claude-key' }),
    card({ key: 'AER-4', createdBy: 'Ada' }),
  ];
  const keys = (filedBy: string[] | null) => filterCards(board, filter({ filedBy })).map((c) => c.key);

  it('draws everything for null, nothing for [], and only the names in a list', () => {
    expect(keys(null)).toEqual(['AER-1', 'AER-2', 'AER-3', 'AER-4']);
    expect(keys([])).toEqual([]);
    expect(keys(['Ada', 'zoe'])).toEqual(['AER-1', 'AER-2', 'AER-4']);
  });

  it('counts each filer and sorts them case-insensitively', () => {
    expect(filedByFacets(board)).toEqual([
      { name: 'Ada', count: 2 },
      { name: 'claude-key', count: 1 },
      { name: 'zoe', count: 1 },
    ]);
  });

  it('skips a card with no filer', () => {
    expect(filedByFacets([card({ createdBy: '' })])).toEqual([]);
  });

  describe('scrubbedFiledBy', () => {
    const offered = ['Ada', 'claude-key', 'zoe'];

    it('leaves null as null', () => {
      expect(scrubbedFiledBy(null, offered)).toBeNull();
    });

    it('collapses a list holding every name, and anything when nothing is offered', () => {
      expect(scrubbedFiledBy(['zoe', 'Ada', 'claude-key'], offered)).toBeNull();
      expect(scrubbedFiledBy(['Ada'], [])).toBeNull();
      expect(scrubbedFiledBy([], [])).toBeNull();
    });

    it('drops a name no card carries, in the offered order', () => {
      expect(scrubbedFiledBy(['zoe', 'gone', 'Ada'], offered)).toEqual(['Ada', 'zoe']);
    });

    it('turns a list that loses every name into null, but keeps a deliberate []', () => {
      expect(scrubbedFiledBy(['gone'], offered)).toBeNull();
      expect(scrubbedFiledBy([], offered)).toEqual([]);
    });
  });

  it('says All, None, the one name, or N of M', () => {
    expect(filedBySummary(null, 3)).toBe('All');
    expect(filedBySummary([], 3)).toBe('None');
    expect(filedBySummary(['Ada'], 3)).toBe('Ada');
    expect(filedBySummary(['Ada', 'zoe'], 3)).toBe('2 of 3');
  });
});

describe('the project facet', () => {
  const board = [
    card({ key: 'AER-1', projectKey: 'AER', type: 'task' }),
    card({ key: 'OPS-1', projectKey: 'OPS', type: 'bug' }),
    card({ key: 'OPS-2', projectKey: 'OPS', type: 'task' }),
  ];

  it('folds cards from other projects', () => {
    expect(filterCards(board, filter({ project: 'OPS' })).map((c) => c.key)).toEqual(['OPS-1', 'OPS-2']);
  });

  it('folds nothing when no project is chosen', () => {
    expect(filterCards(board, filter({ project: '' }))).toHaveLength(3);
  });

  it('ANDs with the type filter rather than instead of it', () => {
    const narrowed = filter({ project: 'OPS', types: ['task'] });
    expect(filterCards(board, narrowed).map((c) => c.key)).toEqual(['OPS-2']);
  });
});

describe('the assignee facet', () => {
  const ada = person('Ada');
  const claude = key('Claude');

  const board = [
    card({ key: 'AER-1', assignee: ada }),
    card({ key: 'AER-2', assignee: claude }),
    card({ key: 'AER-3', assignee: null }),
    card({ key: 'AER-4', assignee: { ...ada, name: 'Ada Lovelace' } }),
  ];

  it('shows the whole board when nobody was chosen', () => {
    expect(filterCards(board, DEFAULT_FILTER)).toHaveLength(4);
  });

  it('draws one identity\'s cards, whatever name they were drawn under', () => {
    // The token is the kind and the id; a rename between reads does not split
    // one person into two facets.
    const mine = filter({ assignee: assigneeToken(ada) });
    expect(filterCards(board, mine).map((c) => c.key)).toEqual(['AER-1', 'AER-4']);
  });

  it('draws only the cards nobody owns', () => {
    expect(filterCards(board, filter({ assignee: UNASSIGNED })).map((c) => c.key)).toEqual(['AER-3']);
  });

  it('ANDs with the other facets, as they AND with each other', () => {
    const bug = card({ key: 'AER-5', type: 'bug', assignee: ada });
    const narrowed = filter({ assignee: assigneeToken(ada), types: ['bug'] });

    expect(filterCards([...board, bug], narrowed).map((c) => c.key)).toEqual(['AER-5']);
  });
});

describe('assigneeFacets', () => {
  it('is the assignees the board actually has, deduped and in picker order', () => {
    const ada = person('Ada');
    const zoe = person('Zoe');
    const claude = key('Claude');

    const facets = assigneeFacets([
      card({ assignee: claude }),
      card({ assignee: zoe }),
      card({ assignee: null }),
      card({ assignee: ada }),
      card({ assignee: ada }),
    ]);

    expect(facets.map((a) => a.name)).toEqual(['Ada', 'Zoe', 'Claude']);
  });

  it('offers nobody at all for a board nobody owns anything on', () => {
    // An "Unassigned" entry is BoardFilters' own, added above these rows:
    // deriving one from cards that have no assignee would be deriving a fact
    // from its own absence.
    expect(assigneeFacets([card(), card()])).toEqual([]);
  });
});

describe('toggleType', () => {
  it('adds a type that is off and removes one that is on', () => {
    const once = toggleType(filter({ types: ['epic'] }), 'bug');
    expect(once.types).toEqual(['epic', 'bug']);
    expect(toggleType(once, 'bug').types).toEqual(['epic']);
  });

  it('keeps the types in canonical order whatever order they were ticked in', () => {
    expect(toggleType(filter({ types: ['epic', 'story', 'bug'] }), 'task').types).toEqual(['epic', 'story', 'task', 'bug']);
    expect(toggleType(filter({ types: ['bug'] }), 'epic').types).toEqual(['epic', 'bug']);
  });

  it('removes one of nine and leaves eight', () => {
    expect(toggleType(DEFAULT_FILTER, 'bug').types).toEqual(['ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'work', 'story', 'task']);
  });

  it('removes the only type left, giving an empty choice in a new object', () => {
    const one = filter({ types: ['bug'] });
    const none = toggleType(one, 'bug');
    expect(none.types).toEqual([]);
    expect(none).not.toBe(one);
  });

  it('leaves the rest of the filter alone', () => {
    const next = toggleType(filter({ types: ['bug'], query: 'cert', needsPerson: true }), 'epic');
    expect(next.query).toBe('cert');
    expect(next.needsPerson).toBe(true);
  });
});

describe('revealType', () => {
  it('adds a type that is missing, in canonical order', () => {
    expect(revealType(DEFAULT_FILTER, 'task').types).toEqual(['ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'work', 'story', 'task', 'bug']);
  });

  it('hands back the same filter when the type is already drawn', () => {
    expect(revealType(DEFAULT_FILTER, 'epic')).toBe(DEFAULT_FILTER);
  });

  it('draws the filed type from an empty choice', () => {
    expect(revealType(filter({ types: [] }), 'task').types).toEqual(['task']);
  });

  it('leaves the rest of the filter alone', () => {
    expect(revealType({ ...DEFAULT_FILTER, query: 'cert' }, 'task').query).toBe('cert');
  });
});

describe('typesSummary', () => {
  it('says None for an empty choice', () => {
    expect(typesSummary([])).toBe('None');
  });

  it('says All for every type and All but for the one missing', () => {
    expect(typesSummary([...ISSUE_TYPES])).toBe('All');
    expect(typesSummary(DEFAULT_FILTER.types)).toBe('All');
    expect(typesSummary(['ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'work', 'story', 'bug'])).toBe('All but tasks');
    expect(typesSummary(['ambition', 'epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'work', 'task', 'bug'])).toBe('All but stories');
    expect(typesSummary(['ambition', 'epic', 'brainstorm', 'screening', 'shaping', 'work', 'story', 'task', 'bug'])).toBe('All but reflections');
    expect(typesSummary(['epic', 'reflection', 'brainstorm', 'screening', 'shaping', 'work', 'story', 'task', 'bug'])).toBe('All but ambitions');
  });

  it('lists one or two types, plural and capitalised, in canonical order', () => {
    expect(typesSummary(['ambition'])).toBe('Ambitions');
    expect(typesSummary(['epic'])).toBe('Epics');
    expect(typesSummary(['story'])).toBe('Stories');
    expect(typesSummary(['task'])).toBe('Tasks');
    expect(typesSummary(['reflection'])).toBe('Reflections');
    expect(typesSummary(['bug'])).toBe('Bugs');
    expect(typesSummary(['epic', 'story'])).toBe('Epics, stories');
    expect(typesSummary(['story', 'task'])).toBe('Stories, tasks');
  });
});

describe('typeCounts', () => {
  const board = [
    card({ key: 'AER-1', type: 'epic' }),
    card({ key: 'AER-2', type: 'task' }),
    card({ key: 'AER-3', type: 'task' }),
  ];

  it('counts every type, and says zero for one with no cards', () => {
    expect(typeCounts(board)).toEqual({ ambition: 0, epic: 1, reflection: 0, brainstorm: 0, screening: 0, shaping: 0, work: 0, story: 0, task: 2, bug: 0 });
  });

  it('counts the cards a filter would hide', () => {
    expect(typeCounts(board).task).toBe(2);
    expect(filterCards(board, toggleType(DEFAULT_FILTER, 'task'))).toHaveLength(1);
  });
});

describe('readBoardTypes / writeBoardTypes', () => {
  it('defaults to every type when nobody has chosen', () => {
    stubStorage();

    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
  });

  it('hands back a copy of the default, never the constant itself', () => {
    stubStorage();

    expect(readBoardTypes()).not.toBe(DEFAULT_TYPES);
  });

  it('round-trips a single type, a subset, and all of them', () => {
    stubStorage();

    for (const types of [['task'], ['epic', 'story', 'bug'], [...ISSUE_TYPES]] as (typeof ISSUE_TYPES)[number][][]) {
      writeBoardTypes(types);
      expect(readBoardTypes()).toEqual(types);
    }
  });

  it('stores a JSON array under its own key', () => {
    const data = stubStorage();

    writeBoardTypes(['epic', 'task']);

    expect(data[BOARD_TYPES_STORAGE_KEY]).toBe('["epic","task"]');
  });

  it('returns a stored list in ISSUE_TYPES order', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["bug","epic"]' });

    expect(readBoardTypes()).toEqual(['epic', 'bug']);
  });

  it('drops types this build does not have and keeps the known ones', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["initiative","task","spike"]' });

    expect(readBoardTypes()).toEqual(['task']);
  });

  it.each([['only unknowns', '["initiative"]'], ['non-JSON', 'epic,task'], ['a string', '"task"'], ['an object', '{}']])(
    'falls back to the default for %s',
    (_, stored) => {
      stubStorage({ [BOARD_TYPES_STORAGE_KEY]: stored });

      expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
    },
  );

  it('reads a saved list of all nine older types as all ten, in any order', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["ambition","epic","reflection","brainstorm","screening","shaping","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["bug","task","story","shaping","screening","brainstorm","reflection","epic","ambition"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
    expect(readBoardTypes()).toContain('work');
  });

  it('reads a saved list of every type but work and shaping as all ten, in any order', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["ambition","epic","reflection","brainstorm","screening","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["bug","task","story","screening","brainstorm","reflection","epic","ambition"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
    expect(readBoardTypes()).toContain('shaping');
    expect(readBoardTypes()).toContain('work');
  });

  it('reads a saved list of every type but screening and shaping as all ten, in any order', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["ambition","epic","reflection","brainstorm","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["bug","task","story","brainstorm","reflection","epic","ambition"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
    expect(readBoardTypes()).toContain('screening');
    expect(readBoardTypes()).toContain('shaping');
  });

  it('reads a saved list of every type but brainstorm, screening and shaping as all ten, in any order', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["ambition","epic","reflection","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["bug","task","story","reflection","epic","ambition"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
    expect(readBoardTypes()).toContain('brainstorm');
    expect(readBoardTypes()).toContain('screening');
    expect(readBoardTypes()).toContain('shaping');
  });

  it('reads a saved list of the five before ambition as all ten, in any order', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["epic","reflection","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["bug","task","story","reflection","epic"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
    expect(readBoardTypes()).toContain('ambition');
    expect(readBoardTypes()).toContain('brainstorm');
    expect(readBoardTypes()).toContain('screening');
    expect(readBoardTypes()).toContain('shaping');
  });

  it('leaves a saved four as four, a saved six with a brainstorm as six, and a saved eight without an epic as eight', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["epic","reflection","story","task"]' });
    expect(readBoardTypes()).toEqual(['epic', 'reflection', 'story', 'task']);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["epic","reflection","brainstorm","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(['epic', 'reflection', 'brainstorm', 'story', 'task', 'bug']);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["ambition","reflection","brainstorm","screening","shaping","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(['ambition', 'reflection', 'brainstorm', 'screening', 'shaping', 'story', 'task', 'bug']);

    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '["ambition","epic","reflection","brainstorm","screening","shaping","work","story","task","bug"]' });
    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
  });

  it('reads a stored empty list as none, not as the default', () => {
    stubStorage({ [BOARD_TYPES_STORAGE_KEY]: '[]' });

    expect(readBoardTypes()).toEqual([]);
  });

  it('round-trips an empty choice', () => {
    stubStorage();

    writeBoardTypes([]);

    expect(readBoardTypes()).toEqual([]);
  });

  it('falls back to the default when storage throws', () => {
    stubStorage({}, true);

    expect(readBoardTypes()).toEqual(DEFAULT_TYPES);
  });

  it('does not throw when storage cannot be written', () => {
    stubStorage({}, true);

    expect(() => writeBoardTypes(['task'])).not.toThrow();
  });
});

describe('readBoardProject / writeBoardProject / initialProject', () => {
  it('defaults to every project when nobody has chosen', () => {
    stubStorage();

    expect(readBoardProject()).toBe('');
  });

  it('round-trips a chosen project', () => {
    stubStorage();

    writeBoardProject('AER');

    expect(readBoardProject()).toBe('AER');
  });

  it('stores an empty choice rather than deleting the key', () => {
    const data = stubStorage({ [BOARD_PROJECT_STORAGE_KEY]: 'AER' });

    writeBoardProject('');

    expect(data[BOARD_PROJECT_STORAGE_KEY]).toBe('');
    expect(readBoardProject()).toBe('');
  });

  it('falls back to every project when storage throws', () => {
    stubStorage({}, true);

    expect(readBoardProject()).toBe('');
    expect(() => writeBoardProject('AER')).not.toThrow();
  });

  it('prefers the URL over what is stored', () => {
    stubStorage({ [BOARD_PROJECT_STORAGE_KEY]: 'AER' });

    expect(initialProject('OPS')).toBe('OPS');
  });

  it('falls back to storage when the URL names no project', () => {
    stubStorage({ [BOARD_PROJECT_STORAGE_KEY]: 'AER' });

    expect(initialProject(null)).toBe('AER');
    expect(initialProject('')).toBe('AER');
  });

  it('falls back to every project when neither the URL nor storage names one', () => {
    stubStorage();

    expect(initialProject(null)).toBe('');
  });
});

describe('scrubbedProject', () => {
  const offered = [{ key: 'AER' }, { key: 'FIL' }];

  it('keeps a project the picker offers', () => {
    expect(scrubbedProject('AER', offered)).toBe('AER');
  });

  it('scrubs a remembered key for a project not offered', () => {
    expect(scrubbedProject('ZED', offered)).toBe('');
  });

  it('scrubs when the picker is hidden for one offered project', () => {
    expect(scrubbedProject('AER', [{ key: 'AER' }])).toBe('');
  });

  it('is already empty and stays so', () => {
    expect(scrubbedProject('', offered)).toBe('');
  });
});

describe('contributions', () => {
  const record: ContributionRecord = {
    pullRequestUrl: null,
    headBranch: null,
    authorLogin: 'someone',
    authorAssociation: 'NONE',
    filedAt: '2026-11-11T00:00:00Z',
    filedBy: 'runner',
  };
  const board = [
    card({ key: 'AER-1' }),
    card({ key: 'AER-2', contribution: record }),
    card({ key: 'AER-3', type: 'epic', contribution: record }),
    card({ key: 'AER-4', contribution: null }),
  ];
  const keys = (choice: 'all' | 'only' | 'hidden') =>
    filterCards(board, filter({ contributions: choice })).map((c) => c.key);

  it('opens on All', () => {
    expect(DEFAULT_FILTER.contributions).toBe('all');
    expect(keys('all')).toEqual(['AER-1', 'AER-2', 'AER-3', 'AER-4']);
  });

  it('Only shows the cards with a record, of any type, and nothing else', () => {
    expect(keys('only')).toEqual(['AER-2', 'AER-3']);
  });

  it('Hidden shows exactly the cards without one', () => {
    expect(keys('hidden')).toEqual(['AER-1', 'AER-4']);
  });

  it('judges a card on its own record, not its stories', () => {
    const epic = card({ key: 'AER-10', type: 'epic' });
    const story = card({ key: 'AER-11', type: 'story', parentKey: 'AER-10', contribution: record });
    const stories = new Map([['AER-10', [story]]]);
    expect(matchesContributions(epic, 'only')).toBe(false);
    expect(filterCards([epic], filter({ contributions: 'only' }), stories)).toEqual([]);
  });

  it('counts as filtering unless it is All', () => {
    expect(isFiltering(filter({ contributions: 'only' }))).toBe(true);
    expect(isFiltering(filter({ contributions: 'hidden' }))).toBe(true);
    expect(isFiltering(filter({ contributions: 'all' }))).toBe(false);
  });

  it('is remembered between visits', () => {
    const data = stubStorage();
    for (const choice of ['all', 'only', 'hidden'] as const) {
      writeBoardContributions(choice);
      expect(data[BOARD_CONTRIBUTIONS_STORAGE_KEY]).toBe(choice);
      expect(readBoardContributions()).toBe(choice);
    }
  });

  it('reads All when nothing, or something unknown, is stored', () => {
    stubStorage();
    expect(readBoardContributions()).toBe('all');
    stubStorage({ [BOARD_CONTRIBUTIONS_STORAGE_KEY]: 'everything' });
    expect(readBoardContributions()).toBe('all');
  });

  it('survives a store that throws', () => {
    stubStorage({}, true);
    expect(readBoardContributions()).toBe('all');
    expect(() => writeBoardContributions('only')).not.toThrow();
  });
});

describe('the board filter kept on a history entry', () => {
  it('reads back the parts that are local to the page', () => {
    const kept = filter({ query: 'cert', needsPerson: true, assignee: 'person:p-Ada', category: 'bug', filedBy: ['Ada', 'zoe'] });
    expect(readBoardFilterState(withBoardFilter({ other: 1 }, kept))).toEqual({
      query: 'cert',
      needsPerson: true,
      assignee: 'person:p-Ada',
      category: 'bug',
      filedBy: ['Ada', 'zoe'],
    });
  });

  it('keeps what else the state held', () => {
    expect(withBoardFilter({ hatchScopeCleared: true }, DEFAULT_FILTER)).toMatchObject({ hatchScopeCleared: true });
  });

  it('reads a deliberate none for Filed by as none', () => {
    expect(readBoardFilterState(withBoardFilter(null, filter({ filedBy: [] }))).filedBy).toEqual([]);
  });

  it('reads the defaults from no state, or state of another shape', () => {
    const defaults = {
      query: '',
      needsPerson: false,
      assignee: '',
      category: '',
      filedBy: null,
    };
    expect(readBoardFilterState(undefined)).toEqual(defaults);
    expect(readBoardFilterState(null)).toEqual(defaults);
    expect(readBoardFilterState({})).toEqual(defaults);
    expect(readBoardFilterState({ [BOARD_FILTER_STATE]: 'cert' })).toEqual(defaults);
    expect(readBoardFilterState({ [BOARD_FILTER_STATE]: null })).toEqual(defaults);
  });

  it('checks each field on its own', () => {
    const state = {
      [BOARD_FILTER_STATE]: { query: 4, needsPerson: 'yes', assignee: ['x'], category: 'weird', filedBy: ['Ada', 3] },
    };
    expect(readBoardFilterState(state)).toEqual({
      query: '',
      needsPerson: false,
      assignee: '',
      category: '',
      filedBy: null,
    });
  });

  it('reads an entry saved with the old Needs me or Blocked switch on as Needs a person on', () => {
    expect(readBoardFilterState({ [BOARD_FILTER_STATE]: { waiting: true } }).needsPerson).toBe(true);
    expect(readBoardFilterState({ [BOARD_FILTER_STATE]: { blocked: true } }).needsPerson).toBe(true);
    expect(readBoardFilterState({ [BOARD_FILTER_STATE]: { waiting: false, blocked: false } }).needsPerson).toBe(false);
    expect(readBoardFilterState({ [BOARD_FILTER_STATE]: { waiting: 'yes', blocked: 1 } }).needsPerson).toBe(false);
  });
});

describe('Needs a person and a parked ticket', () => {
  const asking = Object.assign({ key: 'AER-1', projectKey: 'AER', type: 'task', title: 'AER-1', parentKey: null, assignee: null, createdBy: 'Britta Perry', humanWork: 'agent', openQuestions: 0 }, { openQuestions: 1, parked: { pause: 'own', from: null, since: '2026-01-01T00:00:00Z', by: null } }) as unknown as IssueCard;
  const epic = Object.assign({ key: 'AER-2', projectKey: 'AER', type: 'task', title: 'AER-2', parentKey: null, assignee: null, createdBy: 'Britta Perry', humanWork: 'agent', openQuestions: 0 }, { type: 'epic' }) as unknown as IssueCard;
  const story = Object.assign({ key: 'AER-3', projectKey: 'AER', type: 'task', title: 'AER-3', parentKey: null, assignee: null, createdBy: 'Britta Perry', humanWork: 'agent', openQuestions: 0 }, { type: 'story', parentKey: 'AER-2', openQuestions: 1, parked: { pause: 'own', from: null, since: '2026-01-01T00:00:00Z', by: null } }) as unknown as IssueCard;
  const parkedEpic = Object.assign({ key: 'AER-4', projectKey: 'AER', type: 'task', title: 'AER-4', parentKey: null, assignee: null, createdBy: 'Britta Perry', humanWork: 'agent', openQuestions: 0 }, { type: 'epic', parked: { pause: 'own', from: null, since: '2026-01-01T00:00:00Z', by: null } }) as unknown as IssueCard;
  const ownLevel = Object.assign({ key: 'AER-5', projectKey: 'AER', type: 'task', title: 'AER-5', parentKey: null, assignee: null, createdBy: 'Britta Perry', humanWork: 'agent', openQuestions: 0 }, { type: 'story', parentKey: 'AER-4', humanWork: 'human' }) as unknown as IssueCard;
  const on = { ...DEFAULT_FILTER, needsPerson: true };

  it('never matches a parked card, nor counts a parked dot', () => {
    expect(filterCards([asking], on)).toEqual([]);
    expect(filterCards([epic], on, new Map([['AER-2', [story]]]))).toEqual([]);
    expect(filterCards([parkedEpic], on, new Map([['AER-4', [ownLevel]]]))).toEqual([]);
  });

  it('leaves a parked card to the other filters', () => {
    expect(filterCards([asking], { ...DEFAULT_FILTER, query: 'aer-1' })).toEqual([asking]);
  });
});
