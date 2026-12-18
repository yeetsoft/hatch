import { describe, expect, it } from 'vitest';
import { feedColumnChoices, suggestedFeedColumns } from './feedColumns';
import type { Status } from '../types';

const status = (id: number, sortOrder: number, opts: Partial<Status> = {}): Status => ({
  id,
  name: `status-${id}`,
  sortOrder,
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
  color: '#6b7280',
  ...opts,
});

const stock = [
  status(1, 0),
  status(2, 1),
  status(3, 2),
  status(4, 3, { isWip: true }),
  status(5, 4),
  status(6, 5, { isTerminal: true }),
  status(7, 6, { isDeferred: true }),
];

describe('feedColumnChoices', () => {
  it('is every drawn column that is not terminal, in board order', () => {
    const shuffled = [stock[4], stock[6], stock[0], stock[5], stock[3], stock[1], stock[2]];
    expect(feedColumnChoices(shuffled).map((s) => s.id)).toEqual([1, 2, 3, 4, 5]);
  });
});

describe('suggestedFeedColumns', () => {
  it('is the columns between the first and the first work-in-progress column', () => {
    expect(suggestedFeedColumns(stock)).toEqual([2, 3]);
  });

  it('gives the same answer whatever the columns are called', () => {
    const renamed = stock.map((s) => ({ ...s, name: `other ${s.id * 7}` }));
    expect(suggestedFeedColumns(renamed)).toEqual([2, 3]);
  });

  it('gives the same answer for shuffled input', () => {
    const shuffled = [stock[5], stock[3], stock[0], stock[6], stock[2], stock[4], stock[1]];
    expect(suggestedFeedColumns(shuffled)).toEqual([2, 3]);
  });

  it('is empty where no column is work in progress', () => {
    expect(suggestedFeedColumns(stock.map((s) => ({ ...s, isWip: false })))).toEqual([]);
  });

  it('is empty where the first column after the first is already work in progress', () => {
    expect(suggestedFeedColumns([status(1, 0), status(2, 1, { isWip: true }), status(3, 2)])).toEqual([]);
  });

  it('leaves out a terminal or a deferred column in the middle', () => {
    const board = [
      status(1, 0),
      status(2, 1),
      status(3, 2, { isTerminal: true }),
      status(4, 3, { isDeferred: true }),
      status(5, 4),
      status(6, 5, { isWip: true }),
    ];
    expect(suggestedFeedColumns(board)).toEqual([2, 5]);
  });
});
