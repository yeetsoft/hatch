import { describe, expect, it } from 'vitest';
import {
  awaitingReview,
  columnTracks,
  flowRoles,
  fromImplementation,
  implementation,
  isObviated,
  landingFocus,
  narrowColumns,
  sendBack,
  statusChoices,
  tileFill,
} from './columns';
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

const INBOX = status(1, 0);
const TODO = status(2, 1);
const DONE = status(3, 2, { isTerminal: true });
const SHELVED = status(4, 3, { isDeferred: true });
const PARKED = status(5, 4, { isDeferred: true });

describe('statusChoices', () => {
  it('splits the board from the shelf, in the order given', () => {
    expect(statusChoices([INBOX, TODO, DONE, SHELVED, PARKED])).toEqual({
      lanes: [INBOX, TODO, DONE],
      shelf: [SHELVED, PARKED],
    });
  });

  it('has no shelf on a board with no deferred column', () => {
    expect(statusChoices([INBOX, TODO, DONE])).toEqual({ lanes: [INBOX, TODO, DONE], shelf: [] });
  });
});

describe('landingFocus', () => {
  const statuses = [INBOX, TODO, DONE, SHELVED];

  it('lands on the lane after the current one', () => {
    expect(landingFocus(statuses, INBOX.id)).toBe(TODO.id);
  });

  it('lands on the lane before the current one, from the last lane', () => {
    expect(landingFocus(statuses, DONE.id)).toBe(TODO.id);
  });

  it('lands on the first lane, from a deferred column', () => {
    expect(landingFocus(statuses, SHELVED.id)).toBe(INBOX.id);
  });

  it('lands on the first lane, from an id the board does not recognise', () => {
    expect(landingFocus(statuses, 404)).toBe(INBOX.id);
  });

  it('has nowhere to land on a board with one lane', () => {
    expect(landingFocus([INBOX], INBOX.id)).toBeNull();
  });
});

describe('awaitingReview and implementation', () => {
  it('on a plain board, name review and doing', () => {
    const todo = status(1, 10);
    const doing = status(2, 20);
    const review = status(3, 30);
    const done = status(4, 40, { isTerminal: true });
    const board = [todo, doing, review, done];

    expect(awaitingReview(board)?.id).toBe(review.id);
    expect(implementation(board)?.id).toBe(doing.id);
  });

  it('step back over one protected column before done', () => {
    const todo = status(1, 10);
    const doing = status(2, 20);
    const review = status(3, 30);
    const approved = status(4, 40, { isProtected: true });
    const done = status(5, 50, { isTerminal: true });
    const board = [todo, doing, review, approved, done];

    expect(awaitingReview(board)?.id).toBe(review.id);
    expect(implementation(board)?.id).toBe(doing.id);
  });

  it('step back over two protected columns before done', () => {
    const todo = status(1, 10);
    const doing = status(2, 20);
    const review = status(3, 30);
    const approved = status(4, 40, { isProtected: true });
    const qa = status(5, 50, { isProtected: true });
    const done = status(6, 60, { isTerminal: true });
    const board = [todo, doing, review, approved, qa, done];

    expect(awaitingReview(board)?.id).toBe(review.id);
    expect(implementation(board)?.id).toBe(doing.id);
  });

  it('a protected column mid-board moves nothing', () => {
    const todo = status(1, 10);
    const doing = status(2, 20, { isProtected: true });
    const review = status(3, 30);
    const done = status(4, 40, { isTerminal: true });
    const board = [todo, doing, review, done];

    expect(awaitingReview(board)?.id).toBe(review.id);
    expect(implementation(board)?.id).toBe(doing.id);
  });

  it('a ticked column wins over the computed measurement', () => {
    const todo = status(1, 10, { isImplementation: true });
    const doing = status(2, 20);
    const review = status(3, 30);
    const done = status(4, 40, { isTerminal: true });
    const board = [todo, doing, review, done];

    expect(implementation(board)?.id).toBe(todo.id);
    expect(awaitingReview(board)?.id).toBe(review.id);
  });
});

describe('sendBack', () => {
  it('on a plain board, is the column before doing', () => {
    const todo = status(1, 10);
    const doing = status(2, 20);
    const review = status(3, 30);
    const done = status(4, 40, { isTerminal: true });
    const board = [todo, doing, review, done];

    expect(sendBack(board)?.id).toBe(todo.id);
  });

  it('feeds the ticked implementation column, not a column ticked elsewhere', () => {
    const todo = status(1, 10);
    const doing = status(2, 20, { isImplementation: true });
    const checkA = status(3, 30);
    const review = status(4, 40);
    const done = status(5, 50, { isTerminal: true });
    const board = [todo, doing, checkA, review, done];

    expect(sendBack(board)?.id).toBe(todo.id);
  });

  it('feeds the measured implementation column through agent checks, not the literal next one', () => {
    const todo = status(1, 10);
    const doing = status(2, 20);
    const checkA = status(3, 30);
    const checkB = status(4, 40);
    const review = status(5, 50);
    const done = status(6, 60, { isTerminal: true });
    const board = [todo, doing, checkA, checkB, review, done];

    expect(implementation(board)?.id).toBe(checkB.id);
    expect(sendBack(board)?.id).toBe(checkA.id);
  });

  it('is null on a board with no implementation column', () => {
    const review = status(1, 10);
    const done = status(2, 20, { isTerminal: true });
    const board = [review, done];

    expect(implementation(board)).toBeNull();
    expect(sendBack(board)).toBeNull();
  });

  it('is null where nothing dispatches into the ticked implementation column', () => {
    const doing = status(1, 10, { isImplementation: true });
    const review = status(2, 20);
    const done = status(3, 30, { isTerminal: true });
    const board = [doing, review, done];

    expect(implementation(board)?.id).toBe(doing.id);
    expect(sendBack(board)).toBeNull();
  });
});

describe('isObviated', () => {
  it('is true in a terminal column', () => {
    expect(isObviated(DONE)).toBe(true);
  });

  it('is true in a deferred column', () => {
    expect(isObviated(SHELVED)).toBe(true);
  });

  it('is false in an ordinary column', () => {
    expect(isObviated(TODO)).toBe(false);
  });
});

describe('narrowColumns', () => {
  const cols = [status(1, 1), status(2, 2), status(3, 3)];

  it('is every column when nothing is shown', () => {
    expect([...narrowColumns(cols, [])]).toEqual([1, 2, 3]);
  });

  it('leaves a column with a shown card out', () => {
    expect([...narrowColumns(cols, [{ statusId: 2 }])]).toEqual([1, 3]);
  });

  it('counts a column whose cards the filter hid as narrow', () => {
    // Cards sit in column 1 on the board, but only column 3's survive the filter.
    expect(narrowColumns(cols, [{ statusId: 3 }]).has(1)).toBe(true);
  });

  it('ignores a shown card in no drawn column', () => {
    expect([...narrowColumns(cols, [{ statusId: 99 }])]).toEqual([1, 2, 3]);
  });
});

describe('columnTracks', () => {
  const cols = [status(1, 1), status(2, 2), status(3, 3)];

  it('names one track per column, in column order', () => {
    expect(columnTracks(cols, new Set([1, 3]))).toBe(
      'var(--column-track-narrow) var(--column-track) var(--column-track-narrow)',
    );
  });

  it('is empty with no columns', () => {
    expect(columnTracks([], new Set())).toBe('');
  });
});

describe('tileFill', () => {
  const draft = status(1, 10);
  const breakdown = status(2, 20);
  const backlog = status(3, 30);
  const todo = status(4, 40);
  const doing = status(5, 50, { isImplementation: true });
  const review = status(6, 60);
  const approved = status(7, 70, { isProtected: true });
  const done = status(8, 80, { isTerminal: true });
  const deferred = status(9, 90, { isDeferred: true });
  const stock = [draft, breakdown, backlog, todo, doing, review, approved, done, deferred];

  it('is an outline before the implementation column on the stock board', () => {
    for (const s of [draft, breakdown, backlog, todo]) expect(tileFill(stock, s.id)).toBe('outline');
  });

  it('is solid from the implementation column to the end of the open columns', () => {
    for (const s of [doing, review, approved]) expect(tileFill(stock, s.id)).toBe('solid');
  });

  it('is landed in a terminal column and an outline in a deferred one', () => {
    expect(tileFill(stock, done.id)).toBe('landed');
    expect(tileFill(stock, deferred.id)).toBe('outline');
  });

  it('measures the boundary where nothing is ticked', () => {
    const a = status(1, 10);
    const b = status(2, 20);
    const c = status(3, 30);
    const d = status(4, 40, { isTerminal: true });
    const board = [a, b, c, d];

    expect(implementation(board)?.id).toBe(b.id);
    expect(tileFill(board, a.id)).toBe('outline');
    expect(tileFill(board, b.id)).toBe('solid');
    expect(tileFill(board, c.id)).toBe('solid');
    expect(tileFill(board, d.id)).toBe('landed');
  });

  it('leaves every open column solid where the board has no implementation column', () => {
    const review = status(1, 10);
    const done = status(2, 20, { isTerminal: true });
    const shelf = status(3, 30, { isDeferred: true });
    const board = [review, done, shelf];

    expect(implementation(board)).toBeNull();
    expect(tileFill(board, review.id)).toBe('solid');
    expect(tileFill(board, done.id)).toBe('landed');
    expect(tileFill(board, shelf.id)).toBe('outline');
  });

  it('is solid for a status that is not known yet', () => {
    expect(tileFill(stock, 999)).toBe('solid');
    expect(tileFill(stock, undefined)).toBe('solid');
    expect(tileFill([], todo.id)).toBe('solid');
  });
});

describe('fromImplementation', () => {
  const backlog = status(1, 10);
  const building = status(2, 20, { isImplementation: true });
  const review = status(3, 30);
  const shipped = status(4, 40, { isTerminal: true });
  const shelf = status(5, 50, { isDeferred: true });
  const board = [backlog, building, review, shipped, shelf];

  it('is false left of the implementation column', () => {
    expect(fromImplementation(board, backlog.id)).toBe(false);
  });

  it('is true on it, right of it, and in a terminal column', () => {
    expect(fromImplementation(board, building.id)).toBe(true);
    expect(fromImplementation(board, review.id)).toBe(true);
    expect(fromImplementation(board, shipped.id)).toBe(true);
  });

  it('is false in a deferred column and for a status it does not know', () => {
    expect(fromImplementation(board, shelf.id)).toBe(false);
    expect(fromImplementation(board, 999)).toBe(false);
  });

  it('is false on a board with no implementation column', () => {
    const short = [status(1, 10), status(2, 20, { isTerminal: true })];

    expect(implementation(short)).toBeNull();
    expect(fromImplementation(short, 1)).toBe(false);
    expect(fromImplementation(short, 2)).toBe(false);
  });
});

describe('flowRoles', () => {
  const roles = (statuses: Status[]) => Object.fromEntries(flowRoles(statuses));

  it('puts waiting, in flight and delivered on the stock board', () => {
    const todo = status(1, 0);
    const progress = status(2, 1, { isImplementation: true });
    const review = status(3, 2, { isProtected: true });
    const done = status(4, 3, { isTerminal: true });

    expect(roles([todo, progress, review, done])).toEqual({ 1: 'waiting', 2: 'inFlight', 4: 'delivered' });
  });

  it('reads no name, so a renamed board gets the same icons', () => {
    const todo = status(1, 0, { name: 'Queue' });
    const progress = status(2, 1, { name: 'Cooking', isImplementation: true });
    const done = status(3, 2, { name: 'Shipped', isTerminal: true });

    expect(roles([todo, progress, done])).toEqual({ 1: 'waiting', 2: 'inFlight', 3: 'delivered' });
  });

  it('measures the implementation column when none is ticked', () => {
    const todo = status(1, 0);
    const progress = status(2, 1);
    const review = status(3, 2);
    const done = status(4, 3, { isTerminal: true });

    expect(roles([todo, progress, review, done])).toEqual({ 2: 'inFlight', 1: 'waiting', 4: 'delivered' });
  });

  it('has no waiting icon where the implementation column is drawn first', () => {
    const progress = status(1, 0, { isImplementation: true });
    const review = status(2, 1);
    const done = status(3, 2, { isTerminal: true });

    expect(roles([progress, review, done])).toEqual({ 1: 'inFlight', 3: 'delivered' });
  });

  it('shows only the delivered icon where there is no implementation column', () => {
    expect(roles([status(1, 0, { isTerminal: true })])).toEqual({ 1: 'delivered' });
    expect(roles([status(1, 0), status(2, 1, { isTerminal: true })])).toEqual({ 2: 'delivered' });
  });

  it('gives each shipped column the delivered icon', () => {
    const todo = status(1, 0);
    const progress = status(2, 1, { isImplementation: true });
    const done = status(3, 2, { isTerminal: true });
    const released = status(4, 3, { isTerminal: true });

    expect(roles([todo, progress, done, released])).toEqual({ 1: 'waiting', 2: 'inFlight', 3: 'delivered', 4: 'delivered' });
  });

  it('steps over a deferred column between the waiting column and the implementation column', () => {
    const todo = status(1, 0);
    const shelved = status(2, 1, { isDeferred: true });
    const progress = status(3, 2, { isImplementation: true });
    const done = status(4, 3, { isTerminal: true });

    expect(roles([todo, shelved, progress, done])).toEqual({ 1: 'waiting', 3: 'inFlight', 4: 'delivered' });
  });

  it('gives a shipped column just left of the implementation column the delivered icon, not waiting', () => {
    const done = status(1, 0, { isTerminal: true });
    const progress = status(2, 1, { isImplementation: true });

    expect(roles([done, progress])).toEqual({ 1: 'delivered', 2: 'inFlight' });
  });

  it('gives a deferred column nothing', () => {
    expect(flowRoles([status(1, 0, { isDeferred: true })]).size).toBe(0);
  });
});
