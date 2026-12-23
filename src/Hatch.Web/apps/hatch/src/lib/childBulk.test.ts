import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { IssueCard, Project, Status } from '../types';

/* A plain function behind the mock, not a spy that rejects: vitest 4 leaves a
   rejection a spy returned looking unhandled, and fails the case with it. */
const sent: unknown[] = [];
let answer: () => Promise<unknown> = () => Promise.resolve(null);
vi.mock('../api/client', () => ({
  bulkEditIssues: (request: unknown) => {
    sent.push(request);
    return answer();
  },
}));

import { moveNotes, moveTicked, moveTitle, tickedCards } from './childBulk';
import { bulkBlocked } from './protectedColumns';
import { headTick } from './search';

const TODO = 1;
const DONE = 3;

const status = (id: number, name: string, over: Partial<Status> = {}): Status => ({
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

const TODO_COLUMN = status(TODO, 'To Do');
const DONE_COLUMN = status(DONE, 'Done', { isTerminal: true });
const REVIEW = status(4, 'In Review', { isProtected: true });
const statuses = [TODO_COLUMN, DONE_COLUMN, REVIEW];

const card = (key: string, statusId: number, parentKey: string): IssueCard =>
  ({ key, projectKey: 'AER', title: `${key} title`, statusId, parentKey, rank: 1, pullRequestUrl: null }) as unknown as IssueCard;

const children = [card('AER-2', TODO, 'AER-1'), card('AER-3', DONE, 'AER-1'), card('AER-4', TODO, 'AER-1')];

beforeEach(() => {
  sent.length = 0;
});

describe('tickedCards', () => {
  it('keeps the listed children that are ticked, in the order listed', () => {
    expect(tickedCards(children, new Set(['AER-4', 'AER-2'])).map((c) => c.key)).toEqual(['AER-2', 'AER-4']);
  });

  it('drops a tick for a child no longer listed', () => {
    expect(tickedCards(children, new Set(['AER-2', 'AER-99'])).map((c) => c.key)).toEqual(['AER-2']);
  });
});

describe('the head tick over the ticked children', () => {
  it('reads clear, mixed and all', () => {
    const count = (keys: string[]) => tickedCards(children, new Set(keys)).length;
    expect(headTick(children.length, count([]))).toBe('clear');
    expect(headTick(children.length, count(['AER-2']))).toBe('mixed');
    expect(headTick(children.length, count(['AER-2', 'AER-3', 'AER-4']))).toBe('all');
  });
});

describe('moveTitle', () => {
  it('says the count and the column', () => {
    expect(moveTitle(3, DONE_COLUMN)).toBe('Move 3 to Done?');
  });
});

describe('moveNotes', () => {
  it('names a ticked child already in the column', () => {
    const notes = moveNotes(children, DONE_COLUMN, children, statuses);
    expect(notes.already.map((c) => c.key)).toEqual(['AER-3']);
    expect(notes.withWork).toEqual([]);
  });

  it('names a ticked child with open work beneath it, at any depth', () => {
    const below = [card('AER-5', TODO, 'AER-2'), card('AER-6', TODO, 'AER-5'), card('AER-7', DONE, 'AER-4')];
    const notes = moveNotes(children, DONE_COLUMN, [...children, ...below], statuses);
    // AER-4 has only settled work beneath it, so only AER-2 is named.
    expect(notes.withWork.map((c) => c.key)).toEqual(['AER-2']);
  });
});

describe('the reason a column is blocked', () => {
  it('names the ticked child that would be refused', () => {
    const projectsByKey = new Map([['AER', { canApprove: false } as Project]]);
    const reason = bulkBlocked(REVIEW, tickedCards(children, new Set(['AER-4'])), projectsByKey);
    expect(reason).toMatch(/^AER-4:/);
  });
});

describe('moveTicked', () => {
  it('sends one bulk edit with the ticked keys and the column, then reads the page again', async () => {
    const result = { changed: ['AER-2', 'AER-4'], unchanged: [], failures: [], rekeyed: [] };
    answer = () => Promise.resolve(result);
    const reload = vi.fn().mockResolvedValue(undefined);

    await expect(moveTicked(['AER-2', 'AER-4'], DONE, reload)).resolves.toBe(result);

    expect(sent).toEqual([{ keys: ['AER-2', 'AER-4'], statusId: DONE }]);
    expect(reload).toHaveBeenCalledTimes(1);
  });

  it('reads nothing again when the request is refused whole', async () => {
    answer = () => Promise.reject(new Error('no'));
    const reload = vi.fn();
    await expect(moveTicked(['AER-2'], DONE, reload)).rejects.toThrow('no');
    expect(reload).not.toHaveBeenCalled();
  });
});
