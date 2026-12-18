import { describe, expect, it } from 'vitest';
import type { WorkLogByPlaybook, WorkLogHistory, WorkLogSessions } from '../../../types';
import { blankState, before, COLUMN, DAY, HOUR, issuesOf, NOW, readFrom, sessionOf, withSessions } from './smallState';

const issues = issuesOf([
  { key: 'L-1', type: 'epic', title: 'Epic', statusId: COLUMN.doing },
  { key: 'L-2', type: 'task', title: 'First task', statusId: COLUMN.doing, parentKey: 'L-1' },
  { key: 'L-3', type: 'task', title: 'Second task', statusId: COLUMN.doing, parentKey: 'L-1' },
  { key: 'L-4', type: 'task', title: 'Apart', statusId: COLUMN.doing },
]);

const plan = { playbookKey: '2', playbookFromStatusId: COLUMN.todo, playbookToStatusId: COLUMN.doing, issueType: 'task', playbookModel: 'sonnet', playbookEffort: 'medium' };

/* Ended an hour ago (10 minutes), two hours ago (30), three days ago (5, no
   price), and ten days ago (20, dropped). */
const state = withSessions({ ...blankState(), issues }, [
  ['L-2', sessionOf(1, 1 * HOUR, 10, { ...plan, outcome: 'worked' })],
  ['L-3', sessionOf(2, 2 * HOUR, 30, { ...plan, outcome: 'worked' })],
  ['L-4', sessionOf(3, 3 * DAY, 5, { ...plan, playbookModel: 'opus', outcome: 'worked', costUsd: null })],
  ['L-2', sessionOf(4, 10 * DAY, 20, { ...plan, outcome: 'dropped', reason: 'error', isError: true })],
]);

const range = `from=${before(2 * DAY)}&to=${NOW.toISOString()}`;

describe('GET /api/work-log/sessions', () => {
  it('drops the session outside the range and adds up the rest, with its issue joined on', async () => {
    const { body } = await readFrom<WorkLogSessions>(state, `/api/work-log/sessions?${range}`);
    expect(body.sessions.map((session) => [session.id, session.issueKey, session.issueTitle])).toEqual([
      [1, 'L-2', 'First task'],
      [2, 'L-3', 'Second task'],
    ]);
    expect(body.totals.sessions).toBe(2);
    expect(body.totals.costUsd).toBe(4);
    expect(body.sort).toBe('ended');
    expect(body.top).toBeNull();
  });

  it('reads its span from the whole filter, not the range', async () => {
    const { body } = await readFrom<WorkLogSessions>(state, `/api/work-log/sessions?${range}`);
    expect(body.firstSessionAt).toBe(before(10 * DAY));
    expect(body.lastSessionAt).toBe(before(1 * HOUR));
  });

  it('keeps a session ending at `from` and drops one ending at `to`', async () => {
    const edge = withSessions({ ...blankState(), issues }, [
      ['L-2', sessionOf(1, 1 * DAY, 10)],
      ['L-2', sessionOf(2, 0, 10)],
    ]);
    const { body } = await readFrom<WorkLogSessions>(edge, `/api/work-log/sessions?from=${before(1 * DAY)}&to=${NOW.toISOString()}`);
    expect(body.sessions.map((session) => session.id)).toEqual([1]);
  });

  it('ranks by tokens, limits, and answers the heaviest in top whatever the sort', async () => {
    const { body } = await readFrom<WorkLogSessions>(state, `/api/work-log/sessions?${range}&sort=tokens&limit=1&top=2`);
    expect(body.sessions.map((session) => session.id)).toEqual([2]);
    expect(body.top?.map((session) => session.id)).toEqual([2, 1]);
    const cheap = (await readFrom<WorkLogSessions>(state, `/api/work-log/sessions?${range}&sort=cost&limit=5`)).body;
    expect(cheap.sessions.map((session) => session.id)).toEqual([2, 1]);
  });

  it('filters by an ancestor and below, a project, and an outcome with none as null', async () => {
    const wide = `from=${before(30 * DAY)}&to=${NOW.toISOString()}`;
    const ids = async (extra: string): Promise<number[]> =>
      (await readFrom<WorkLogSessions>(state, `/api/work-log/sessions?${wide}&sort=ended&${extra}`)).body.sessions.map((session) => session.id);
    expect(await ids('ancestorKey=L-1')).toEqual([1, 2, 4]);
    expect(await ids('ancestorKey=L-4')).toEqual([3]);
    expect(await ids('projectId=99')).toEqual([]);
    expect(await ids('outcome=dropped')).toEqual([4]);
    expect(await ids('outcome=none')).toEqual([]);
  });
});

describe('GET /api/work-log/history', () => {
  it('buckets by the hour for a day, snapped outward, with the empty hours as zeros', async () => {
    const { body } = await readFrom<WorkLogHistory>(state, `/api/work-log/history?from=${before(1 * DAY)}&to=${NOW.toISOString()}&offsetMinutes=0`);
    expect(body.bucket).toBe('hour');
    expect(body.from).toBe('2031-03-13T09:00:00.000Z');
    expect(body.to).toBe('2031-03-14T10:00:00.000Z');
    expect(body.buckets).toHaveLength(25);
    expect(body.buckets.reduce((sum, bucket) => sum + bucket.totals.sessions, 0)).toBe(body.totals.sessions);
    expect(body.totals.sessions).toBe(2);
    expect(body.buckets.filter((bucket) => bucket.totals.sessions === 0 && bucket.totals.totalTokens === 0)).toHaveLength(23);
    expect(body.buckets[0].start < body.buckets[1].start).toBe(true);
  });

  it('buckets by the day for a longer range, on the reader\'s own midnight', async () => {
    const asked = `from=2031-03-09T00:00:00.000Z&to=2031-03-14T00:00:00.000Z`;
    const utc = (await readFrom<WorkLogHistory>(state, `/api/work-log/history?${asked}&offsetMinutes=0`)).body;
    expect(utc.bucket).toBe('day');
    expect(utc.buckets).toHaveLength(5);
    expect(utc.totals.sessions).toBe(1);
    const east = (await readFrom<WorkLogHistory>(state, `/api/work-log/history?${asked}&offsetMinutes=120`)).body;
    expect(east.from).toBe('2031-03-08T22:00:00.000Z');
    expect(east.buckets).toHaveLength(6);
    expect(east.firstSessionAt).toBe(before(10 * DAY));
  });
});

describe('GET /api/work-log/by-playbook', () => {
  it('folds the sessions that ran the same way, and names their columns', async () => {
    const wide = `from=${before(30 * DAY)}&to=${NOW.toISOString()}`;
    const { body } = await readFrom<WorkLogByPlaybook>(state, `/api/work-log/by-playbook?${wide}&outcome=worked`);
    expect(body.rows).toHaveLength(2);
    const [heavy, light] = body.rows;
    // Sessions 1 and 2 ran under the same playbook on the same model: one row.
    expect([heavy.sessions, heavy.model, heavy.fromStatusName, heavy.toStatusName]).toEqual([2, 'sonnet', 'To Do', 'Doing']);
    expect(heavy.totalTokens).toBe(40 * 110);
    expect(heavy.costUsd).toBe(4);
    expect([light.sessions, light.model, light.unpricedSessions]).toEqual([1, 'opus', 1]);
    expect(heavy.totalTokens).toBeGreaterThan(light.totalTokens);
  });

  it('keeps a different outcome apart, and holds to the range', async () => {
    const wide = `from=${before(30 * DAY)}&to=${NOW.toISOString()}`;
    const all = (await readFrom<WorkLogByPlaybook>(state, `/api/work-log/by-playbook?${wide}`)).body.rows;
    expect(all.map((row) => [row.outcome, row.sessions])).toContainEqual(['dropped', 1]);
    expect(all.find((row) => row.outcome === 'dropped')?.errors).toBe(1);
    const recent = (await readFrom<WorkLogByPlaybook>(state, `/api/work-log/by-playbook?${range}`)).body.rows;
    expect(recent.reduce((sum, row) => sum + row.sessions, 0)).toBe(2);
  });

  it('keeps what set the model apart, with unknown as its own group', async () => {
    const mixed = withSessions({ ...blankState(), issues }, [
      ['L-2', sessionOf(1, 1 * HOUR, 30, { ...plan, modelFrom: 'row' })],
      ['L-3', sessionOf(2, 2 * HOUR, 20, { ...plan, modelFrom: 'pick' })],
      ['L-4', sessionOf(3, 3 * HOUR, 10, plan)],
    ]);
    const { body } = await readFrom<WorkLogByPlaybook>(mixed, `/api/work-log/by-playbook?${range}`);
    expect(body.rows.map((row) => [row.modelFrom, row.sessions])).toEqual([['row', 1], ['pick', 1], [null, 1]]);
  });
});
