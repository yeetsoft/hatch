import { describe, expect, it } from 'vitest';
import { DEFAULT_FILTER } from './filter';
import {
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
  it('asks nothing for the stacked layout, open or filtered', () => {
    expect(parkedRead(true, true, { ...DEFAULT_FILTER, query: 'x' })).toBeUndefined();
  });

  it('asks for counts while closed, with nothing but the project filtering', () => {
    expect(parkedRead(false, false, DEFAULT_FILTER)).toBe('counts');
    expect(parkedRead(false, false, { ...DEFAULT_FILTER, project: 'AER' })).toBe('counts');
  });

  it('asks for the cards while open, or while anything else filters', () => {
    expect(parkedRead(false, true, DEFAULT_FILTER)).toBe('cards');
    expect(parkedRead(false, false, { ...DEFAULT_FILTER, query: 'x' })).toBe('cards');
    expect(parkedRead(false, false, { ...DEFAULT_FILTER, needsPerson: true })).toBe('cards');
    expect(parkedRead(false, false, { ...DEFAULT_FILTER, types: ['bug'] })).toBe('cards');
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
