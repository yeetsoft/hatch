import { describe, expect, it } from 'vitest';
import type { ShownTodo } from '../keep';
import { sortWalk } from './sortWalk';

const todo = (key: string): ShownTodo => ({
  key,
  title: key,
  state: 'open',
  inInbox: true,
  askedBy: null,
  source: null,
  dueAt: null,
  assignee: null,
  createdAt: '2026-12-01T09:00:00Z',
  closedAt: null,
  tickets: [],
  comments: [],
  events: [],
});

describe('sortWalk', () => {
  it('is the inbox, unchanged, with nothing skipped', () => {
    const inbox = [todo('A'), todo('B'), todo('C')];

    expect(sortWalk(inbox, []).map((one) => one.key)).toEqual(['A', 'B', 'C']);
  });

  it('keeps the inbox’s order, landed todos first, and Skip still sends one to the end', () => {
    const inbox = [todo('L1'), todo('L2'), todo('N1')];

    expect(sortWalk(inbox, []).map((one) => one.key)).toEqual(['L1', 'L2', 'N1']);
    expect(sortWalk(inbox, ['L1']).map((one) => one.key)).toEqual(['L2', 'N1', 'L1']);
  });

  it('moves a skipped todo to the end', () => {
    const inbox = [todo('A'), todo('B'), todo('C')];

    expect(sortWalk(inbox, ['A']).map((one) => one.key)).toEqual(['B', 'C', 'A']);
  });

  it('keeps several skipped todos in the order they were skipped', () => {
    const inbox = [todo('A'), todo('B'), todo('C')];

    expect(sortWalk(inbox, ['B', 'A']).map((one) => one.key)).toEqual(['C', 'B', 'A']);
  });

  it('skipping the same todo again moves it to the end once more, not twice', () => {
    const inbox = [todo('A'), todo('B'), todo('C')];

    expect(sortWalk(inbox, ['A', 'A']).map((one) => one.key)).toEqual(['B', 'C', 'A']);
  });

  it('leaves out a skipped key the inbox no longer holds', () => {
    const inbox = [todo('B'), todo('C')];

    expect(sortWalk(inbox, ['A', 'B']).map((one) => one.key)).toEqual(['C', 'B']);
  });

  it('leaves out a chosen todo the inbox still holds, as it does before the choice is sent', () => {
    const inbox = [todo('A'), todo('B'), todo('C')];

    expect(sortWalk(inbox, [], ['A']).map((one) => one.key)).toEqual(['B', 'C']);
  });

  it('leaves out a chosen todo that was skipped before it was chosen', () => {
    const inbox = [todo('A'), todo('B'), todo('C')];

    expect(sortWalk(inbox, ['A', 'B'], ['A']).map((one) => one.key)).toEqual(['C', 'B']);
  });
});
