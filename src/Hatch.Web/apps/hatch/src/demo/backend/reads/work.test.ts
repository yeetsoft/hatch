import { describe, expect, it } from 'vitest';
import type { QueueEntry, Work } from '../../../types';
import { resolveSample } from '../../sample';
import { buildPlaybook } from '../../sample/build';
import { runners as sampleRunners } from '../../sample/runners';
import { blankState, COLUMN, issuesOf, NOW, questionOf, readFrom, HOUR } from './smallState';

const runners = resolveSample(sampleRunners, NOW);

/* The board has one move with a playbook, To Do to Doing, and Doing is where
   code gets written (the column before review). So a To Do issue's
   dependencies matter, and nothing else has a session to dispatch. */
const state = {
  ...blankState(),
  playbooks: [
    buildPlaybook({ id: 1, fromStatusId: COLUMN.todo, fromStatusName: 'To Do', toStatusId: COLUMN.doing, toStatusName: 'Doing', prompt: 'Go.', types: ['task'], model: 'sonnet', deniedTools: ['Bash(rm:*)'] }),
  ],
  issues: issuesOf([
    { key: 'W-0', type: 'story', title: 'Parent', statusId: COLUMN.doing },
    { key: 'W-1', type: 'task', title: 'Waits on a person', statusId: COLUMN.todo, parentKey: 'W-0' },
    { key: 'W-2', type: 'task', title: 'Clear', statusId: COLUMN.todo, parentKey: 'W-0' },
    { key: 'W-3', type: 'task', title: 'Waits on one', statusId: COLUMN.todo, dependsOnKeys: ['W-5'] },
    { key: 'W-4', type: 'task', title: 'Waits on two', statusId: COLUMN.todo, dependsOnKeys: ['W-5', 'W-6', 'W-9'] },
    { key: 'W-7', type: 'task', title: 'Not yet', statusId: COLUMN.todo, readyAt: '2031-03-20T00:00:00.000Z' },
    { key: 'W-5', type: 'task', title: 'Doing', statusId: COLUMN.doing },
    { key: 'W-6', type: 'task', title: 'In review', statusId: COLUMN.review },
    { key: 'W-9', type: 'task', title: 'Done', statusId: COLUMN.done },
  ]),
  questions: [questionOf(1, 'W-1', HOUR), questionOf(2, 'W-1', 2 * HOUR), questionOf(3, 'W-2', HOUR, 'build')],
  runners,
};

const queue = async (query = ''): Promise<QueueEntry[]> => (await readFrom<QueueEntry[]>(state, `/api/work/queue${query}`)).body;

describe('GET /api/work/queue', () => {
  it('lists every issue outside the closed columns in board order, with the move each would make', async () => {
    const entries = await queue();
    expect(entries.map((entry) => entry.issue.key)).toEqual(['W-1', 'W-2', 'W-3', 'W-4', 'W-7', 'W-0', 'W-5', 'W-6']);
    const clear = entries.find((entry) => entry.issue.key === 'W-2');
    expect(clear?.fromStatus.name).toBe('To Do');
    expect(clear?.toStatus?.name).toBe('Doing');
    expect(clear).toMatchObject({ kind: 'advance', hop: false, hopKind: null, model: 'sonnet', deniedTools: ['Bash(rm:*)'], blocked: null, blockedKind: null });
    const last = entries[entries.length - 1];
    expect([last.fromStatus.name, last.toStatus?.name, last.model, last.deniedTools]).toEqual(['Review', 'Done', null, null]);
  });

  it('says why each is blocked, the first reason that applies', async () => {
    const reason = Object.fromEntries((await queue()).map((entry) => [entry.issue.key, [entry.blockedKind, entry.blocked]]));
    expect(reason['W-1']).toEqual(['person', '2 unanswered questions - it is waiting on a person, not on an agent']);
    expect(reason['W-2']).toEqual([null, null]);
    expect(reason['W-3']).toEqual(['dependency', 'W-5 is not done, and this cannot be implemented until it is']);
    expect(reason['W-4']).toEqual(['dependency', 'W-5 and W-6 are not done, and this cannot be implemented until they are']);
    expect(reason['W-7']).toEqual(['other', 'not workable until 2031-03-20']);
  });

  it('names the takers of a clear row only when asked, and why the rest cannot take it while there are fewer than two', async () => {
    expect((await queue()).every((entry) => entry.takers === undefined && entry.untaken === undefined)).toBe(true);
    const asked = await queue('?takers=true');
    const clear = asked.find((entry) => entry.issue.key === 'W-2');
    expect(clear?.takers).toEqual(['Nimbus', 'Pipette']);
    expect(clear?.untaken).toBeUndefined();
    expect(asked.find((entry) => entry.issue.key === 'W-1')?.takers).toBeUndefined();

    const few = await readFrom<QueueEntry[]>({ ...state, runners: runners.filter((runner) => runner.name !== 'Nimbus') }, '/api/work/queue?takers=true');
    const one = few.body.find((entry) => entry.issue.key === 'W-2');
    expect(one?.takers).toEqual(['Pipette']);
    expect(one?.untaken).toEqual([{ runner: 'Sprocket', reason: 'out of usage until 2031-03-14 11:30 UTC' }]);
  });

  it('ignores asRunner', async () => {
    expect(await queue('?asRunner=Nimbus')).toEqual(await queue());
  });

  it('carries the issue text by default, and empties it - leaving everything else - only when asked not to', async () => {
    const described = {
      ...state,
      issues: issuesOf([{ key: 'D-1', type: 'task', title: 'Described', statusId: COLUMN.todo, description: 'A description.', specification: 'A Specification.' }]),
    };
    const describedQueue = async (query = ''): Promise<QueueEntry[]> => (await readFrom<QueueEntry[]>(described, `/api/work/queue${query}`)).body;

    const whole = (await describedQueue('?takers=true'))[0];
    expect(whole.issue.description).toBe('A description.');
    expect(whole.issue.specification).toBe('A Specification.');

    const empty = (await describedQueue('?takers=true&descriptions=false'))[0];
    expect(empty.issue.description).toBe('');
    expect(empty.issue.specification).toBe('');
    expect(empty.blocked).toBe(whole.blocked);
    expect(empty.takers).toEqual(whole.takers);
    expect(described.issues[0].description).toBe('A description.');
  });
});

describe('GET /api/work/next', () => {
  it('skips the blocked issue and takes the first clear one with a playbook', async () => {
    const { status, body } = await readFrom<Work>(state, '/api/work/next');
    expect(status).toBe(200);
    expect(body.issue.key).toBe('W-2');
    expect(body.blocked).toBeNull();
    expect(body.playbook?.id).toBe(1);
    expect(body.toStatus?.name).toBe('Doing');
    expect(body.children).toEqual([]);
    expect(body.questions.map((question) => question.id)).toEqual([3]);
  });

  it('narrows to the issues beneath an ancestor, and is 204 where none is clear', async () => {
    expect((await readFrom<Work>(state, '/api/work/next?ancestorKey=W-0')).body.issue.key).toBe('W-2');
    expect((await readFrom<Work>(state, '/api/work/next?ancestorKey=W-3')).status).toBe(204);
    const held = { ...state, questions: [...state.questions, questionOf(4, 'W-2', HOUR)] };
    const { status } = await readFrom<Work>({ ...held, issues: held.issues.filter((issue) => issue.key !== 'W-3' && issue.key !== 'W-4' && issue.key !== 'W-7') }, '/api/work/next');
    expect(status).toBe(204);
  });

  it('gives the children of the issue it answers', async () => {
    const asParent = { ...state, playbooks: [buildPlaybook({ id: 2, fromStatusId: COLUMN.doing, fromStatusName: 'Doing', toStatusId: COLUMN.review, toStatusName: 'Review', prompt: 'Go.' })] };
    const { body } = await readFrom<Work>(asParent, '/api/work/next');
    expect(body.issue.key).toBe('W-0');
    expect(body.children.map((child) => child.key)).toEqual(['W-1', 'W-2']);
  });
});
