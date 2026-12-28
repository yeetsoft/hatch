import { describe, expect, it } from 'vitest';
import { GO_TO_LIMIT, SEARCH_ROW, byActivity, entryKeys, goToRows, goToStatus, issueTabPath, keepHighlight, pastedKeyTarget, searchTabPath, whereOnBoard, wholeKey } from './goTo';
import type { IssueCard, Status } from '../types';

/* Spread onto rather than written whole, so a new field on IssueCard is one
   edit here and not one per case - the same shape issuePicker.test.ts uses. */
const card = (key: string, over: Partial<IssueCard> = {}): IssueCard => ({
  key,
  projectKey: key.slice(0, key.lastIndexOf('-')),
  type: 'task',
  title: 'A title',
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

const numbered = (project: string, ...indexes: number[]) => indexes.map((n) => card(`${project}-${n}`));
const keys = (cards: IssueCard[], query: string) => goToRows(cards, query).rows.map((r) => r.card.key);

describe('goToRows: numbers', () => {
  const board = numbered('AER', 1, 2, 10, 11, 12, 19, 20, 100, 110, 111, 211, 13);

  it('lists every issue whose number begins with the digits, lowest first', () => {
    expect(keys(board, '1')).toEqual(['AER-1', 'AER-10', 'AER-11', 'AER-12', 'AER-13', 'AER-19', 'AER-100', 'AER-110', 'AER-111']);
  });

  it('does not list 211 for 11', () => {
    expect(keys(board, '11')).toEqual(['AER-11', 'AER-110', 'AER-111']);
  });

  it('reads leading zeros as no number at all', () => {
    expect(keys(board, '01')).toEqual([]);
  });

  it('puts every project`s issue 1 before any issue 10', () => {
    const two = [...numbered('AER', 1, 10), ...numbered('BQX', 1, 10)];
    expect(keys(two, '1')).toEqual(['AER-1', 'BQX-1', 'AER-10', 'BQX-10']);
  });

  it('is a rule on the whole query, so a project key with digits is not a number', () => {
    const board = [card('A1B-5'), card('AER-1')];
    expect(keys(board, '1')).toEqual(['AER-1']);
  });
});

describe('goToRows: keys', () => {
  const board = numbered('AER', 3, 13, 30, 31, 300);

  it('lists the keys that begin with what was typed, and not AER-13', () => {
    for (const query of ['AER-3', 'aer-3', 'aer3']) {
      expect(keys(board, query)).toEqual(['AER-3', 'AER-30', 'AER-31', 'AER-300']);
    }
  });

  it('takes the project half alone', () => {
    expect(keys([...numbered('AER', 1), ...numbered('BQX', 1)], 'bq')).toEqual(['BQX-1']);
  });

  it('gives a query with nothing but punctuation no key match', () => {
    expect(keys(board, '-')).toEqual([]);
  });

  it('gives an empty or blank query no rows', () => {
    expect(goToRows(board, '')).toEqual({ rows: [], total: 0 });
    expect(goToRows(board, '   ')).toEqual({ rows: [], total: 0 });
  });

  it('marks the typed characters, across the hyphen', () => {
    const [row] = goToRows([card('AER-30')], 'aer3').rows;
    expect(row.field).toBe('key');
    expect(row.marks).toEqual([{ start: 0, end: 5 }]);
    expect(goToRows([card('AER-30')], 'aer-3').rows[0].marks).toEqual([{ start: 0, end: 5 }]);
    expect(goToRows([card('AER-30')], 'ae').rows[0].marks).toEqual([{ start: 0, end: 2 }]);
  });

  it('marks the digits of a number match on the number', () => {
    expect(goToRows([card('AER-110')], '11').rows[0].marks).toEqual([{ start: 4, end: 6 }]);
  });
});

describe('goToRows: titles', () => {
  it('finds titles that hold every word, in any order, sorted by key', () => {
    const board = [
      card('AER-9', { title: 'Peek: the description box scrolls' }),
      card('AER-2', { title: 'Board: filters live in the URL' }),
      card('AER-4', { title: 'The description of a filter' }),
    ];
    expect(keys(board, 'description peek')).toEqual(['AER-9']);
    expect(keys(board, 'the description')).toEqual(['AER-4', 'AER-9']);
  });

  it('marks every occurrence of every word, merged where they touch', () => {
    const [row] = goToRows([card('AER-1', { title: 'Board board: filters' })], 'board filters').rows;
    expect(row.field).toBe('title');
    expect(row.marks).toEqual([
      { start: 0, end: 5 },
      { start: 6, end: 11 },
      { start: 13, end: 20 },
    ]);
  });

  it('lists a key match before a title match', () => {
    const board = [card('AER-2', { title: 'Mentions 1 in passing' }), card('AER-10', { title: 'Nothing' })];
    expect(keys(board, '1')).toEqual(['AER-10', 'AER-2']);
  });

  it('lists an issue once, however it matched', () => {
    const board = [card('AER-1', { title: 'Fix AER-1 regression' })];
    const result = goToRows(board, 'aer-1');
    expect(result.rows).toHaveLength(1);
    expect(result.rows[0].field).toBe('key');
    expect(result.total).toBe(1);
  });

  it('lets a several-word query match titles only', () => {
    expect(keys([card('AER-1', { title: 'one two' })], 'aer one')).toEqual([]);
  });
});

describe('goToRows: the limit', () => {
  const many = Array.from({ length: GO_TO_LIMIT + 12 }, (_, i) => card(`AER-${i + 1}`));

  it('draws at most the limit and counts the rest', () => {
    const result = goToRows(many, 'aer');
    expect(result.rows).toHaveLength(GO_TO_LIMIT);
    expect(result.total).toBe(many.length);
  });

  it('does not mutate what it was handed', () => {
    const before = many.map((c) => c.key);
    goToRows(many, 'aer');
    expect(many.map((c) => c.key)).toEqual(before);
  });
});

describe('goToRows: the tab scope', () => {
  const board = [
    card('AER-1', { title: 'Shared words here' }),
    card('FIL-1', { title: 'Shared words there' }),
    card('FIL-10', { title: 'Another one' }),
    card('AER-2', { title: 'Only aer' }),
  ];
  const scoped = (query: string, scope = ['AER']) => goToRows(board, query, scope);

  it('lists only in-scope issues for words from a title', () => {
    expect(scoped('shared').rows.map((r) => r.card.key)).toEqual(['AER-1']);
  });

  it('lists only in-scope issues for a key prefix', () => {
    expect(scoped('aer').rows.map((r) => r.card.key)).toEqual(['AER-1', 'AER-2']);
    expect(scoped('fil').rows).toEqual([]);
    expect(scoped('FIL-').rows).toEqual([]);
  });

  it('lists an out-of-scope issue first, marked, for its whole key', () => {
    for (const typed of ['FIL-1', 'fil-1', 'fil1', ' FIL-1 ']) {
      const result = scoped(typed);
      expect(result.rows.map((r) => r.card.key)).toEqual(['FIL-1']);
      expect(result.rows[0].outOfScope).toBe(true);
      expect(result.total).toBe(1);
    }
  });

  it('puts the out-of-scope exact key ahead of in-scope rows', () => {
    const wide = [card('AER-1'), card('AER-2', { title: 'fil1 in a title' }), card('FIL-1')];
    const rows = goToRows(wide, 'fil1', ['AER']).rows;
    expect(rows.map((r) => [r.card.key, r.outOfScope])).toEqual([
      ['FIL-1', true],
      ['AER-2', false],
    ]);
  });

  it('never takes the exception for a two-word query', () => {
    expect(scoped('fil-1 shared').rows).toEqual([]);
    expect(scoped('FIL 1').rows).toEqual([]);
  });

  it('does not mark an in-scope key', () => {
    expect(scoped('AER-1').rows.map((r) => r.outOfScope)).toEqual([false]);
  });

  it('lists everything with no scope, and marks nothing', () => {
    const rows = goToRows(board, 'shared', []).rows;
    expect(rows.map((r) => r.card.key)).toEqual(['AER-1', 'FIL-1']);
    expect(rows.every((r) => !r.outOfScope)).toBe(true);
    expect(goToRows(board, 'fil-1').rows.every((r) => !r.outOfScope)).toBe(true);
  });
});

describe('byActivity', () => {
  it('puts the later time first, comparing instants and not text', () => {
    expect(byActivity('2026-03-02T00:00:00Z', '2026-03-01T00:00:00Z')).toBeLessThan(0);
    expect(byActivity('2026-03-01T00:00:00Z', '2026-03-02T00:00:00Z')).toBeGreaterThan(0);
    // 23:00 at +05:00 is 18:00 UTC: earlier than 20:00 UTC although it sorts later as text.
    expect(byActivity('2026-03-01T23:00:00+05:00', '2026-03-01T20:00:00Z')).toBeGreaterThan(0);
    expect(byActivity('2026-03-01T12:00:00Z', '2026-03-01T12:00:00.000+00:00')).toBe(0);
  });

  it('puts a missing time after every dated one', () => {
    expect(byActivity(undefined, '2026-03-01T00:00:00Z')).toBeGreaterThan(0);
    expect(byActivity('2026-03-01T00:00:00Z', null)).toBeLessThan(0);
    expect(byActivity(null, undefined)).toBe(0);
  });
});

describe('goToRows: most recently active first', () => {
  const at = (days: number) => new Date(Date.UTC(2026, 0, 1 + days)).toISOString();

  it('lists 123 by activity, with an old key of another project below them', () => {
    const board = [
      card('ITEM-123', { activityAt: at(1) }),
      card('AER-123', { activityAt: at(20) }),
      card('AER-1230', { activityAt: at(30) }),
      card('BQX-1234', { activityAt: at(10) }),
    ];

    expect(keys(board, '123')).toEqual(['AER-1230', 'AER-123', 'BQX-1234', 'ITEM-123']);
  });

  it('breaks a tie by number, and puts a card with no time last', () => {
    const board = [card('AER-12'), card('AER-11', { activityAt: at(2) }), card('AER-10', { activityAt: at(2) }), card('AER-13', { activityAt: at(9) })];

    expect(keys(board, '1')).toEqual(['AER-13', 'AER-10', 'AER-11', 'AER-12']);
  });

  it('lists the issue whose whole key was typed first', () => {
    const board = [card('AER-4', { activityAt: at(1) }), card('AER-40', { activityAt: at(9) }), card('AER-41', { activityAt: at(5) })];

    expect(keys(board, 'aer4')).toEqual(['AER-4', 'AER-40', 'AER-41']);
    expect(keys(board, '4')).toEqual(['AER-40', 'AER-41', 'AER-4']);
  });

  it('keeps a whole key outside the scope ahead of the rest', () => {
    const board = [card('AER-4', { activityAt: at(9) }), card('FIL-4', { activityAt: at(1) }), card('AER-41', { activityAt: at(5) })];
    const rows = goToRows(board, 'fil4', ['AER']).rows;

    expect(rows.map((r) => r.card.key)).toEqual(['FIL-4']);
    expect(rows[0].outOfScope).toBe(true);
  });

  it('lists title rows most recently active first, after the key rows', () => {
    const board = [
      card('AER-1', { title: 'Old fix', activityAt: at(1) }),
      card('AER-2', { title: 'New fix', activityAt: at(9) }),
      card('AER-3', { title: 'Mid fix', activityAt: at(5) }),
    ];

    expect(keys(board, 'fix')).toEqual(['AER-2', 'AER-3', 'AER-1']);
  });
});

describe('keepHighlight', () => {
  const rows = goToRows(numbered('AER', 1, 2, 3), 'aer').rows.map((r) => ({ key: r.card.key }));

  it('keeps the same key while it is still listed', () => {
    expect(keepHighlight(rows, 'AER-2')).toBe('AER-2');
  });

  it('falls to the first row when its issue has gone, or nothing was highlighted', () => {
    expect(keepHighlight(rows, 'AER-9')).toBe('AER-1');
    expect(keepHighlight(rows, null)).toBe('AER-1');
  });

  it('lands a null highlight on the new first row when the order changes', () => {
    const before = [{ key: 'AER-1' }, { key: 'AER-2' }];
    const after = [{ key: 'AER-2' }, { key: 'AER-1' }];

    expect(keepHighlight(before, null)).toBe('AER-1');
    expect(keepHighlight(after, null)).toBe('AER-2');
    // Once moved, it stays on its key through the reorder.
    expect(keepHighlight(after, 'AER-1')).toBe('AER-1');
  });

  it('is null when there are no rows', () => {
    expect(keepHighlight([], 'AER-1')).toBeNull();
  });
});

describe('entryKeys', () => {
  it('lists the rows then the search row, for a non-blank query', () => {
    const rows = goToRows(numbered('AER', 1, 2, 3), 'aer').rows.map((r) => ({ key: r.card.key }));
    expect(entryKeys(rows, 'aer')).toEqual(['AER-1', 'AER-2', 'AER-3', SEARCH_ROW]);
  });

  it('is just the search row when nothing matches a non-blank query', () => {
    expect(entryKeys([], 'zzz')).toEqual([SEARCH_ROW]);
  });

  it('is empty for a blank query', () => {
    expect(entryKeys([], '  ')).toEqual([]);
  });
});

describe('goToStatus', () => {
  it('says what can be typed for an empty prompt', () => {
    expect(goToStatus('  ', 0, 0)).toBe('type a key, a number, or words from a title');
  });

  it('counts, and pluralises', () => {
    expect(goToStatus('aer', 1, 1)).toBe('1 issue');
    expect(goToStatus('aer', 4, 4)).toBe('4 issues');
  });

  it('says so when the list is cut', () => {
    expect(goToStatus('1', 50, 112)).toBe('50 of 112 — keep typing');
  });

  it('says so when nothing matches', () => {
    expect(goToStatus('zzz', 0, 0)).toBe('no issue matches');
  });

  it('says Loading… for a lookup still out only while nothing is drawn', () => {
    expect(goToStatus('455', 0, 0, { pending: true })).toBe('Loading…');
    expect(goToStatus('455', 3, 3, { pending: true })).toBe('3 issues');
  });

  it('says keep typing when the server left rows out', () => {
    expect(goToStatus('4', 50, 111, { more: true })).toBe('50 of 111 — keep typing');
    expect(goToStatus('4', 50, 50, { more: true })).toBe('50+ — keep typing');
    expect(goToStatus('4', 3, 3, { more: false })).toBe('3 issues');
  });

  it('is unchanged once ready', () => {
    expect(goToStatus('aer', 4, 4)).toBe('4 issues');
    expect(goToStatus('zzz', 0, 0)).toBe('no issue matches');
  });
});

describe('whereOnBoard', () => {
  const columns = [status(1), status(2)];
  const visible = new Set(['AER-1']);

  it('is drawn when the card is in a drawn column and the filter lets it through', () => {
    expect(whereOnBoard(card('AER-1'), visible, columns)).toBe('drawn');
  });

  it('is filtered when the filter is hiding it', () => {
    expect(whereOnBoard(card('AER-2'), visible, columns)).toBe('filtered');
  });

  it('is undrawn in a column the board does not draw, even when the filter hides it too', () => {
    expect(whereOnBoard(card('AER-1', { statusId: 9 }), visible, columns)).toBe('undrawn');
    expect(whereOnBoard(card('AER-2', { statusId: 9 }), visible, columns)).toBe('undrawn');
  });

  it('is drawn for a card folded behind waiting, because the fold will open', () => {
    const waiting = card('AER-1', { readyAt: '2999-01-01' });
    expect(whereOnBoard(waiting, visible, columns)).toBe('drawn');
  });
});

describe('goToRows: an issue the server folded off the board', () => {
  // AER-5 is not in the array at all - the server never sent it - which is not
  // the same as whereOnBoard's 'undrawn' (a card still here, in a column not drawn).
  const board = [card('AER-4'), card('AER-6')];

  it('is never found: the console offers nothing for a key it was not handed', () => {
    expect(goToRows(board, 'AER-5')).toEqual({ rows: [], total: 0 });
  });

  it('still finds the cards it was handed, so the empty result is the fold and not the fixture', () => {
    expect(keys(board, 'AER-4')).toEqual(['AER-4']);
  });
});

describe('wholeKey', () => {
  it('is the key, upper-cased, for one whole key', () => {
    expect(wholeKey('HA-455')).toBe('HA-455');
    expect(wholeKey('ha-455')).toBe('HA-455');
    expect(wholeKey(' HA-455 ')).toBe('HA-455');
    expect(wholeKey('FIL-1')).toBe('FIL-1');
    expect(wholeKey('h2-7')).toBe('H2-7');
  });

  it.each(['HA455', 'HA-', '-455', '455', 'HA-455 x', 'HA-0', 'HA-045', 'HA-455-1', 'H A-455', '', '   ', 'HA-12345678901'])(
    'is not a key: %j',
    (text) => {
      expect(wholeKey(text)).toBeNull();
    },
  );
});

describe('pastedKeyTarget', () => {
  const board = [card('HA-455'), card('HA-456')];

  it('is the card the board holds, matched in any case', () => {
    expect(pastedKeyTarget('ha-455', false, board)).toEqual({ card: board[0] });
  });

  it('is the key alone when the board holds no card for it', () => {
    expect(pastedKeyTarget('HA-9000', false, board)).toEqual({ key: 'HA-9000' });
  });

  it('is a key outside the tab scope all the same: nothing is checked first', () => {
    expect(pastedKeyTarget('ZZ-3', false, board)).toEqual({ key: 'ZZ-3' });
  });

  it('is null once the highlight was moved, even for a whole key', () => {
    expect(pastedKeyTarget('HA-455', true, board)).toBeNull();
  });

  it('is null for a query that is not one whole key', () => {
    expect(pastedKeyTarget('455', false, board)).toBeNull();
    expect(pastedKeyTarget('HA-455 x', false, board)).toBeNull();
    expect(pastedKeyTarget('', false, board)).toBeNull();
  });
});

describe('issueTabPath', () => {
  it('is the issue page when the tab has no scope', () => {
    expect(issueTabPath('HA-455', [])).toBe('/issues/HA-455');
  });

  it('carries one scoped project in the address', () => {
    expect(issueTabPath('HA-455', ['AER'])).toBe('/issues/HA-455?scope=AER');
  });

  it('keeps the commas of a scope of two', () => {
    expect(issueTabPath('HA-455', ['AER', 'FIL'])).toBe('/issues/HA-455?scope=AER,FIL');
  });
});

describe('searchTabPath', () => {
  it('is the Search page for the text, with no scope', () => {
    expect(searchTabPath('dash', [])).toBe('/search?q=dash');
  });

  it('adds the scope after the text', () => {
    expect(searchTabPath('dash', ['AER'])).toBe('/search?q=dash&scope=AER');
    expect(searchTabPath('dash', ['AER', 'FIL'])).toBe('/search?q=dash&scope=AER,FIL');
  });

  it('encodes text that needs it and trims it', () => {
    expect(searchTabPath('  a&b c ', ['AER'])).toBe('/search?q=a%26b+c&scope=AER');
  });

  it('is null for blank text, as the Search row is', () => {
    expect(searchTabPath('', ['AER'])).toBeNull();
    expect(searchTabPath('   ', [])).toBeNull();
  });
});
