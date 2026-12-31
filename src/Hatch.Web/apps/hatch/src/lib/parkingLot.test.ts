import { describe, expect, it } from 'vitest';
import { DEFAULT_FILTER } from './filter';
import {
  applyLevel,
  applyMove,
  everyCard,
  lotCards,
  lotCountWords,
  lotNote,
  lotStatuses,
  lotWhereWords,
  parkedRead,
  parkingLot,
  readLotOpen,
  withLotOpen,
} from './parkingLot';
import type { IssueCard, Project, Status, TerminalCount } from '../types';

const card = (key: string, statusId: number, over: Partial<IssueCard> = {}): IssueCard =>
  ({
    key,
    projectKey: 'AER',
    type: 'task',
    title: key,
    statusId,
    parentKey: null,
    parked: null,
    ...over,
  }) as IssueCard;

const parked = (key: string, statusId: number, over: Partial<IssueCard> = {}): IssueCard =>
  card(key, statusId, { parked: { pause: 'own', from: null, since: '2026-01-01T00:00:00Z', by: null }, ...over });

const status = (id: number, name: string, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, ...over }) as Status;

const COLUMNS = [status(1, 'Draft'), status(2, 'To Do'), status(3, 'Done', { isTerminal: true })];
const count = (statusId: number, n: number, projectKey = 'AER'): TerminalCount => ({ statusId, projectKey, count: n });

describe('parkedRead', () => {
  it('asks for counts while closed, with nothing but the project filtering', () => {
    expect(parkedRead(false, DEFAULT_FILTER)).toBe('counts');
    expect(parkedRead(false, { ...DEFAULT_FILTER, project: 'AER' })).toBe('counts');
  });

  it('asks for the cards while open, or while anything else filters', () => {
    expect(parkedRead(true, DEFAULT_FILTER)).toBe('cards');
    expect(parkedRead(false, { ...DEFAULT_FILTER, query: 'x' })).toBe('cards');
    expect(parkedRead(false, { ...DEFAULT_FILTER, needsPerson: true })).toBe('cards');
    expect(parkedRead(false, { ...DEFAULT_FILTER, types: ['bug'] })).toBe('cards');
  });
});

describe('the lot on the history entry', () => {
  it('reads closed from an entry that says nothing', () => {
    expect(readLotOpen(null)).toBe(false);
    expect(readLotOpen({ other: true })).toBe(false);
  });

  it('keeps the rest of the state', () => {
    const state = withLotOpen({ boardFilter: 1 }, true);
    expect(state).toEqual({ boardFilter: 1, parkingLot: true });
    expect(readLotOpen(state)).toBe(true);
  });
});

describe('everyCard', () => {
  it('is the columns alone, as the same array, with nothing to add', () => {
    const issues = [card('AER-1', 1)];
    expect(everyCard(issues, undefined, null)).toBe(issues);
    expect(everyCard(issues, [], null)).toBe(issues);
  });

  it('takes each key once, the columns first', () => {
    const fresh = card('AER-1', 1);
    const all = everyCard([fresh], [parked('AER-2', 1)], parked('AER-1', 2));
    expect(all.map((c) => c.key)).toEqual(['AER-1', 'AER-2']);
    expect(all[0]).toBe(fresh);
  });
});

describe('applyMove', () => {
  const statuses = [...COLUMNS, status(4, 'Deferred', { isDeferred: true })];
  const board = { issues: [card('AER-1', 1)], parkedCards: [parked('AER-2', 1), parked('AER-3', 1)], statuses };
  const moved = (key: string, statusId: number) =>
    [...board.issues, ...board.parkedCards].map((c) => (c.key === key ? { ...c, statusId } : c));

  it('keeps a lot card in the lot under its new column', () => {
    const after = applyMove(board, moved('AER-2', 2), 'AER-2');
    expect(after.issues.map((c) => c.key)).toEqual(['AER-1']);
    expect(after.parkedCards?.map((c) => [c.key, c.statusId])).toEqual([
      ['AER-2', 2],
      ['AER-3', 1],
    ]);
  });

  it('moves a lot card into the columns, unparked, when it lands done or deferred', () => {
    for (const target of [3, 4]) {
      const after = applyMove(board, moved('AER-2', target), 'AER-2');
      expect(after.issues.map((c) => c.key)).toEqual(['AER-1', 'AER-2']);
      expect(after.issues[1].parked).toBeNull();
      expect(after.parkedCards?.map((c) => c.key)).toEqual(['AER-3']);
    }
  });

  it('leaves the lot alone for a drop, which is worked out over the columns', () => {
    const after = applyMove(board, [{ ...board.issues[0], statusId: 2 }], 'AER-1');
    expect(after.parkedCards).toBe(board.parkedCards);
    expect(after.issues[0].statusId).toBe(2);
  });

  it('keeps a card read by key out of the columns', () => {
    const extra = parked('AER-9', 1);
    const after = applyMove(board, [...board.issues, { ...extra, statusId: 2 }], 'AER-9');
    expect(after.issues.map((c) => c.key)).toEqual(['AER-1']);
  });
});

describe('lotCards', () => {
  const projects = new Map([['AER', { storiesOnEpics: true } as Project]]);
  const keys = (cards: IssueCard[], carried = new Set<string>(), all = cards) =>
    lotCards(cards, COLUMNS, carried, all, projects).map((c) => c.key);

  it('drops dots, and anything in a column with no cell', () => {
    const cards = [parked('AER-1', 1), parked('AER-2', 2), card('AER-3', 3), card('AER-4', 4)];
    expect(keys(cards, new Set(['AER-2']))).toEqual(['AER-1']);
  });

  it('drops the dots of an epic past the cut, parked with it or not', () => {
    const inherited = card('AER-2', 2, {
      type: 'story',
      parentKey: 'AER-1',
      parked: { pause: 'ancestor', from: 'AER-1', since: '2026-01-01T00:00:00Z', by: null },
    });
    const ownLevel = card('AER-3', 2, { type: 'story', parentKey: 'AER-1' });
    expect(keys([inherited, ownLevel])).toEqual([]);
  });

  it('drops a childless work ticket whose parent is past the cut, and keeps one with children', () => {
    const childless = card('AER-2', 2, { type: 'work', parentKey: 'AER-1', hasChildren: false });
    const parent = card('AER-3', 2, { type: 'work', parentKey: 'AER-1', hasChildren: true });
    expect(keys([childless, parent])).toEqual(['AER-3']);
  });

  it('keeps a story parked on its own account', () => {
    expect(keys([parked('AER-2', 2, { type: 'story', parentKey: 'AER-1' })])).toEqual(['AER-2']);
  });
});

describe('parkingLot', () => {
  const lot = (over: Partial<Parameters<typeof parkingLot>[0]> = {}) => {
    const cards = over.cards ?? [parked('AER-1', 1), parked('AER-2', 2)];
    return parkingLot({
      columns: COLUMNS,
      parkedCounts: [count(1, 1), count(2, 1)],
      columnCounts: undefined,
      loaded: true,
      cards,
      matched: cards,
      all: cards,
      columnCards: [],
      scopeKeys: [],
      filter: DEFAULT_FILTER,
      ...over,
    });
  };

  it('is nothing where the scope holds no parked ticket', () => {
    expect(lot({ parkedCounts: [] })).toBeNull();
    expect(lot({ parkedCounts: undefined })).toBeNull();
    expect(lot({ scopeKeys: ['OTH'] })).toBeNull();
  });

  it('has a cell under every column but a done one', () => {
    expect(lotStatuses(COLUMNS).map((s) => s.id)).toEqual([1, 2]);
    expect(lot()!.cells.map((c) => [c.status.id, c.track])).toEqual([
      [1, 0],
      [2, 1],
    ]);
  });

  it('counts from the counts while the cards are not here', () => {
    const closed = lot({ loaded: false, cards: [], matched: [], parkedCounts: [count(1, 2), count(2, 3)] })!;
    expect(closed.count).toBe(5);
    expect(lotWhereWords(closed.where)).toBe('Draft 2 · To Do 3');
    expect(closed.cells.every((c) => c.unloaded === 0)).toBe(true);
  });

  it('follows the project picker', () => {
    const counts = [count(1, 2), count(1, 4, 'OTH')];
    const picked = lot({ parkedCounts: counts, filter: { ...DEFAULT_FILTER, project: 'OTH' }, loaded: false })!;
    expect(picked.count).toBe(4);
  });

  it('counts the matching cards under any other filter, and says when none does', () => {
    const none = lot({ filter: { ...DEFAULT_FILTER, query: 'zzz' }, matched: [] })!;
    expect(none.count).toBe(0);
    expect(lotCountWords(none.count)).toBe('none match the filter');
    expect(none.where).toEqual([]);
  });

  it('keeps the counts under a filter until the cards land', () => {
    expect(lot({ filter: { ...DEFAULT_FILTER, query: 'zzz' }, loaded: false, cards: [], matched: [] })!.count).toBe(2);
  });

  it('says how many cards a cell has not loaded', () => {
    const cut = lot({ parkedCounts: [count(1, 40)], cards: [parked('AER-1', 1)] })!;
    expect(cut.cells[0]).toMatchObject({ unloaded: 39, total: 40 });
  });

  it('says everything is parked when no column in view holds a card', () => {
    expect(lot()!.everything).toBe(true);
    expect(lotNote(true)).toBe('Everything in view is parked');
    expect(lot({ columnCards: [card('AER-9', 1)] })!.everything).toBe(false);
    // A card not loaded is a card all the same.
    expect(lot({ columnCounts: [count(2, 1)] })!.everything).toBe(false);
    // Done work does not stand in the way.
    expect(lot({ columnCards: [card('AER-9', 3)] })!.everything).toBe(true);
    // Nor does another project's, with one picked.
    const picked = lot({ columnCards: [card('OTH-1', 1, { projectKey: 'OTH' })], filter: { ...DEFAULT_FILTER, project: 'AER' } })!;
    expect(picked.everything).toBe(true);
  });
});

describe('applyLevel', () => {
  const statuses = [...COLUMNS, status(4, 'Deferred', { isDeferred: true })];
  const NOW = '2026-02-03T04:05:06Z';
  const at = (key: string, rank: number, over: Partial<IssueCard> = {}): IssueCard =>
    card(key, 1, { rank, priority: 'normal', priorityOwn: 'inherit', priorityFrom: null, expedited: false, ...over });
  const paused = (key: string, rank: number, over: Partial<IssueCard> = {}): IssueCard =>
    at(key, rank, {
      priority: 'paused',
      priorityOwn: 'paused',
      parked: { pause: 'own', from: null, since: '2026-01-01T00:00:00Z', by: null },
      ...over,
    });
  const keys = (list: IssueCard[] | undefined) => list?.map((c) => c.key);

  const open = {
    statuses,
    issues: [at('AER-1', 1), at('AER-2', 2), at('AER-3', 3)],
    parkedCards: [paused('AER-9', 9)],
    parkedCounts: [count(1, 1)],
    columnCounts: [count(1, 3)],
  };
  const level = (
    board: Parameters<typeof applyLevel>[0],
    key: string,
    next: Parameters<typeof applyLevel>[2],
    extra: IssueCard[] = [],
  ) => {
    const all = [...board.issues, ...(board.parkedCards ?? []), ...extra];
    return applyLevel(board, all.find((c) => c.key === key)!, next, all, NOW);
  };

  it('moves a paused card into the lot and both counts with it', () => {
    const paint = level(open, 'AER-2', 'paused')!;

    expect(keys(paint.issues)).toEqual(['AER-1', 'AER-3']);
    expect(keys(paint.parkedCards)).toEqual(['AER-2', 'AER-9']);
    expect(paint.parkedCounts).toEqual([count(1, 2)]);
    expect(paint.columnCounts).toEqual([count(1, 2)]);
    expect(paint.card).toMatchObject({
      priority: 'paused',
      priorityOwn: 'paused',
      expedited: false,
      parked: { pause: 'own', from: null, since: NOW, by: null },
    });
  });

  it('counts a parking with the lot closed, and in a column it had no parked card in', () => {
    const paint = level({ ...open, parkedCards: undefined, parkedCounts: [] }, 'AER-2', 'paused')!;

    expect(paint.parkedCards).toBeUndefined();
    expect(paint.parkedCounts).toEqual([count(1, 1)]);
  });

  it('gives a column with no count of its cards none', () => {
    expect(level({ ...open, columnCounts: [count(2, 4)] }, 'AER-2', 'paused')!.columnCounts).toEqual([count(2, 4)]);
    expect(level({ ...open, columnCounts: undefined }, 'AER-2', 'paused')!.columnCounts).toBeUndefined();
  });

  it('brings a parked card back to its column at its rank', () => {
    const board = { ...open, issues: [at('AER-1', 1), at('AER-3', 30)] };
    const paint = level(board, 'AER-9', 'normal')!;

    expect(keys(paint.issues)).toEqual(['AER-1', 'AER-9', 'AER-3']);
    expect(paint.parkedCards).toEqual([]);
    expect(paint.parkedCounts).toEqual([]);
    expect(paint.columnCounts).toEqual([count(1, 4)]);
    expect(paint.card.parked).toBeNull();
  });

  it('brings back a card the page read by key alone', () => {
    const board = { ...open, parkedCards: undefined };
    const paint = level(board, 'AER-9', 'low', [paused('AER-9', 9)])!;

    expect(keys(paint.issues)).toEqual(['AER-1', 'AER-2', 'AER-3', 'AER-9']);
    expect(paint.parkedCounts).toEqual([]);
  });

  it('paints nothing where the read asked nothing about parked cards', () => {
    expect(level({ ...open, parkedCounts: undefined }, 'AER-2', 'paused')).toBeNull();
  });

  it('paints nothing where the card stays parked, or stays out of the lot', () => {
    expect(level(open, 'AER-9', 'paused')).toBeNull();
    expect(level(open, 'AER-2', 'expedited')).toBeNull();
  });

  it('parks nothing in a done or a deferred column', () => {
    for (const statusId of [3, 4]) {
      const board = { ...open, issues: [at('AER-1', 1, { statusId })] };
      expect(level(board, 'AER-1', 'paused')).toBeNull();
    }
  });

  it('keeps a card of a paused project parked whatever its own level', () => {
    const board = { ...open, parkedCards: [paused('AER-9', 9, { projectPriority: 'paused' })] };

    expect(level(board, 'AER-9', 'normal')).toBeNull();
  });

  it('parks a card whose inherit reaches a paused parent, and names the parent', () => {
    const board = { ...open, issues: [at('AER-2', 2, { parentKey: 'AER-9', priorityOwn: 'low', priority: 'low' })] };
    const paint = level(board, 'AER-2', 'inherit')!;

    expect(paint.card).toMatchObject({
      priorityOwn: 'inherit',
      priority: 'paused',
      priorityFrom: 'AER-9',
      parked: { pause: 'ancestor', from: 'AER-9', since: NOW, by: null },
    });
  });

  it('unparks on inherit with no parent, or a parent that is not paused', () => {
    expect(level(open, 'AER-9', 'inherit')!.card).toMatchObject({ priority: 'normal', parked: null });

    const board = { ...open, parkedCards: [paused('AER-9', 9, { parentKey: 'AER-1' })] };
    expect(level(board, 'AER-9', 'inherit')!.card.parked).toBeNull();
  });

  it('says nothing of an inherit under a parent the page does not hold', () => {
    const board = { ...open, parkedCards: [paused('AER-9', 9, { parentKey: 'AER-404' })] };

    expect(level(board, 'AER-9', 'inherit')).toBeNull();
  });

  it("takes an epic's dots with it and counts the epic alone", () => {
    const dot = at('AER-3', 3, { type: 'story', parentKey: 'AER-1' });
    const board = { ...open, issues: [at('AER-1', 1, { type: 'epic' }), dot] };
    const paint = applyLevel(board, board.issues[0], 'paused', board.issues, NOW, [dot])!;

    expect(paint.issues).toEqual([]);
    expect(keys(paint.parkedCards)).toContain('AER-3');
    expect(paint.parkedCounts).toEqual([count(1, 2)]);
  });

  it('leaves a dot held past the horizon where it is', () => {
    const past = at('AER-4', 4, { type: 'story', parentKey: 'AER-1' });
    const board = { ...open, issues: [at('AER-1', 1, { type: 'epic' })] };
    const paint = applyLevel(board, board.issues[0], 'paused', board.issues, NOW, [past])!;

    expect(keys(paint.parkedCards)).not.toContain('AER-4');
  });
});
