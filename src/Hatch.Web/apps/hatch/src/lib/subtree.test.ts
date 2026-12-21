import { describe, expect, it } from 'vitest';
import { closeOffer } from './closeSubtree';
import { remandOffer } from './remand';
import { inBoardOrder, subtreeBoard } from './subtree';
import type { IssueCard, Status } from '../types';

const status = (id: number, over: Partial<Status> = {}): Status =>
  ({ id, name: `col ${id}`, sortOrder: id, isTerminal: false, isDeferred: false, ...over }) as Status;

const statuses = [status(1), status(2), status(3, { isTerminal: true }), status(4, { isDeferred: true })];

const card = (key: string, statusId: number, parentKey: string | null, over: Partial<IssueCard> = {}): IssueCard =>
  ({
    key,
    projectKey: key.split('-')[0],
    title: `${key} title`,
    statusId,
    rank: 1024,
    parentKey,
    expedited: false,
    ...over,
  }) as IssueCard;

describe('inBoardOrder', () => {
  it('puts the search\'s project-and-number order back into the board\'s', () => {
    const found = [card('AA-2', 2, 'AA-1'), card('AA-10', 1, 'AA-1', { rank: 2000 }), card('AA-3', 1, 'AA-1', { rank: 1000 })];

    expect(inBoardOrder(found).map((c) => c.key)).toEqual(['AA-3', 'AA-10', 'AA-2']);
  });

  it('floats an expedited card above the rest of its column, and breaks a tie by number, not text', () => {
    const found = [card('AA-9', 1, null), card('AA-10', 1, null), card('AA-11', 1, null, { expedited: true })];

    expect(inBoardOrder(found).map((c) => c.key)).toEqual(['AA-11', 'AA-9', 'AA-10']);
  });

  it('leaves the list it was given as it was', () => {
    const found = [card('AA-2', 2, null), card('AA-1', 1, null)];
    inBoardOrder(found);
    expect(found.map((c) => c.key)).toEqual(['AA-2', 'AA-1']);
  });
});

describe('subtreeBoard', () => {
  const self = card('AA-1', 2, null);
  const under = [card('AA-3', 2, 'AA-2'), card('AA-2', 1, 'AA-1'), card('AA-4', 3, 'AA-2')];

  it('is what the close offer wants: the open cards at every depth, in board order', () => {
    const offer = closeOffer(subtreeBoard(self, under, statuses), 'AA-1', 2, 3);

    expect(offer?.cards.map((c) => c.key)).toEqual(['AA-2', 'AA-3']);
  });

  it('is what the remand offer wants: the issue\'s own title, and what goes with it', () => {
    const offer = remandOffer(subtreeBoard(self, under, statuses), 'AA-1');

    expect(offer?.title).toBe('AA-1 title');
    expect(offer?.cards.map((c) => c.key)).toEqual(['AA-2', 'AA-3']);
  });

  it('offers nothing to close for an issue with nothing under it', () => {
    expect(closeOffer(subtreeBoard(self, [], statuses), 'AA-1', 2, 3)).toBeNull();
  });
});
