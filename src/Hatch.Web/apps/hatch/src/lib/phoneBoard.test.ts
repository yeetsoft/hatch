import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  BOARD_VIEW_STORAGE_KEY,
  columnSections,
  lotGroups,
  pinnedBoard,
  readBoardView,
  resolveBoardLayout,
  startsCollapsed,
  writeBoardView,
} from './phoneBoard';
import { boardColumns } from './columns';
import type { Lot, LotCell } from './parkingLot';
import type { LineageCard } from './lineage';
import type { Status } from '../types';

/** A localStorage that holds what it is given, and can be made to throw - the
    same stub confirmationLifetime.test.ts uses for its storage pair. */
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
    removeItem: (k: string) => {
      if (throws) throw new Error('blocked');
      delete data[k];
    },
  };
  vi.stubGlobal('window', { localStorage: storage });
  return data;
}

afterEach(() => vi.unstubAllGlobals());

const status = (over: Partial<Status>): Status => ({
  id: 1,
  name: 'Some column',
  sortOrder: 0,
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
  color: '#000000',
  ...over,
});

describe('columnSections', () => {
  it('is boardColumns, so the two layouts can never disagree about column order', () => {
    expect(columnSections).toBe(boardColumns);
  });
});

describe('startsCollapsed', () => {
  it('is true for a terminal column', () => {
    expect(startsCollapsed(status({ isTerminal: true }))).toBe(true);
  });

  it('is true for a deferred column', () => {
    expect(startsCollapsed(status({ isDeferred: true }))).toBe(true);
  });

  it('is false for an ordinary column', () => {
    expect(startsCollapsed(status({}))).toBe(false);
  });
});

describe('readBoardView / writeBoardView', () => {
  it('defaults to stacked when nobody has chosen', () => {
    stubStorage();

    expect(readBoardView()).toBe('stacked');
  });

  it('forgets a choice saved under the old name, and removes it', () => {
    const data = stubStorage({ 'hatch.board.view': 'full' });

    expect(readBoardView()).toBe('stacked');
    expect(data).not.toHaveProperty(['hatch.board.view']);
  });

  it('round-trips both choices', () => {
    stubStorage();
    writeBoardView('full');
    expect(readBoardView()).toBe('full');

    writeBoardView('stacked');
    expect(readBoardView()).toBe('stacked');
  });

  it('falls back to stacked for a value this build does not offer', () => {
    stubStorage({ [BOARD_VIEW_STORAGE_KEY]: 'kanban' });

    expect(readBoardView()).toBe('stacked');
  });

  it('falls back to stacked when storage throws', () => {
    stubStorage({}, true);

    expect(readBoardView()).toBe('stacked');
  });

  it('does not throw when storage cannot be written', () => {
    stubStorage({}, true);

    expect(() => writeBoardView('full')).not.toThrow();
  });
});

describe('resolveBoardLayout', () => {
  it('is always full off the phone, whatever is stored', () => {
    expect(resolveBoardLayout(false, 'stacked')).toBe('full');
    expect(resolveBoardLayout(false, 'full')).toBe('full');
  });

  it('echoes the stored view on the phone', () => {
    expect(resolveBoardLayout(true, 'stacked')).toBe('stacked');
    expect(resolveBoardLayout(true, 'full')).toBe('full');
  });
});

describe('pinnedBoard', () => {
  it('pins only when the phone and standalone hold together', () => {
    expect(pinnedBoard(true, true)).toBe(true);
    expect(pinnedBoard(true, false)).toBe(false);
    expect(pinnedBoard(false, true)).toBe(false);
    expect(pinnedBoard(false, false)).toBe(false);
  });
});

describe('lotGroups', () => {
  const card = (key: string) => ({ key }) as LineageCard;
  const cell = (id: number, over: Partial<LotCell> = {}): LotCell => ({
    status: status({ id }),
    track: id,
    cards: [],
    unloaded: 0,
    total: 0,
    ...over,
  });
  const lot = (over: Partial<Lot>): Lot => ({ count: 0, where: [], everything: false, cells: [], ...over });

  it('keeps the cells with a card, or one still to load, in board order', () => {
    const groups = lotGroups(
      lot({
        cells: [cell(1, { cards: [card('AER-1')] }), cell(2), cell(3, { unloaded: 4 })],
        where: [
          { statusId: 1, name: 'Draft', count: 1 },
          { statusId: 3, name: 'Backlog', count: 4 },
        ],
      }),
    );
    expect(groups.map((g) => [g.status.id, g.count])).toEqual([
      [1, 1],
      [3, 4],
    ]);
  });

  it('counts 0 where the strip names no share for the column', () => {
    expect(lotGroups(lot({ cells: [cell(1, { unloaded: 2 })] }))[0].count).toBe(0);
  });
});
