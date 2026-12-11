import { describe, expect, it } from 'vitest';
import type { ActivityPage, IssueEvent } from '../../../types';
import { blankState, before, COLUMN, issuesOf, MINUTE, readFrom } from './smallState';

function event(id: number, agoMs: number): IssueEvent {
  return { id, actor: 'Ada', kind: 'commented', payload: null, at: before(agoMs) };
}

const state = {
  ...blankState(),
  issues: issuesOf([
    { key: 'V-1', type: 'task', title: 'One', statusId: COLUMN.todo },
    { key: 'V-2', type: 'task', title: 'Two', statusId: COLUMN.todo },
  ]),
  // Newest first within an issue, as the API holds them. Events 3 and 4 tie.
  events: {
    'V-1': [event(3, 10 * MINUTE), event(1, 50 * MINUTE)],
    'V-2': [event(4, 10 * MINUTE), event(2, 30 * MINUTE)],
  },
};

describe('GET /api/activity', () => {
  it('flattens every issue newest first, a tie broken by the higher id', async () => {
    const { body } = await readFrom<ActivityPage>(state, '/api/activity');
    expect(body.events.map((one) => [one.id, one.issueKey])).toEqual([
      [4, 'V-2'],
      [3, 'V-1'],
      [2, 'V-2'],
      [1, 'V-1'],
    ]);
    expect(body.hasMore).toBe(false);
  });

  it('pages by offset and limit, and says whether another page follows', async () => {
    const first = (await readFrom<ActivityPage>(state, '/api/activity?limit=3')).body;
    expect(first.events.map((one) => one.id)).toEqual([4, 3, 2]);
    expect(first.hasMore).toBe(true);
    const second = (await readFrom<ActivityPage>(state, '/api/activity?limit=3&offset=3')).body;
    expect(second.events.map((one) => one.id)).toEqual([1]);
    expect(second.hasMore).toBe(false);
    const exact = (await readFrom<ActivityPage>(state, '/api/activity?limit=2&offset=2')).body;
    expect(exact.hasMore).toBe(false);
  });

  it('narrows to a project', async () => {
    expect((await readFrom<ActivityPage>(state, '/api/activity?projectId=99')).body).toEqual({ events: [], hasMore: false });
  });
});
