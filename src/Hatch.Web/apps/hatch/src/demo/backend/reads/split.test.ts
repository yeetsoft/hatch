import { describe, expect, it } from 'vitest';
import type { Issue, SplitPlan } from '../../../types';
import { blankState, COLUMN, issuesOf, readFrom } from './smallState';

/* An epic with a person's own story, one that follows it, a free one and a done one - and a ticket elsewhere that depends on the first. */
const state = {
  ...blankState(),
  issues: issuesOf([
    { key: 'E-1', type: 'epic', title: 'Saved cards', statusId: COLUMN.doing },
    { key: 'S-1', type: 'story', title: 'Needs the provider', statusId: COLUMN.todo, parentKey: 'E-1', humanWork: 'human' },
    { key: 'T-1', type: 'task', title: 'Under it', statusId: COLUMN.todo, parentKey: 'S-1', humanWork: 'human' },
    { key: 'S-2', type: 'story', title: 'Free', statusId: COLUMN.doing, parentKey: 'E-1' },
    { key: 'S-3', type: 'story', title: 'Finished', statusId: COLUMN.done, parentKey: 'E-1' },
    { key: 'X-1', type: 'story', title: 'Elsewhere', statusId: COLUMN.todo, dependsOnKeys: ['S-1'] },
    { key: 'W-1', type: 'story', title: 'Waits on the epic', statusId: COLUMN.todo, dependsOnKeys: ['E-1'] },
  ]),
};

describe('GET /api/issues/:key/split', () => {
  it('lists the stuck tickets of an epic where none is named, and moves nothing', async () => {
    const { status, body } = await readFrom<SplitPlan>(state, '/api/issues/E-1/split');

    expect(status).toBe(200);
    expect(body.key).toBe('E-1');
    expect(body.stuck.map((s) => s.key)).toEqual(['S-1']);
    expect(body.moves).toEqual([]);
    expect(body.done).toBe(1);
  });

  it('moves the ticket named, and all under it, and leaves the rest', async () => {
    const { body } = await readFrom<SplitPlan>(state, '/api/issues/E-1/split?blocked=S-1');

    expect(body.moves.map((t) => t.key)).toEqual(['S-1', 'T-1']);
    expect(body.moves.every((t) => t.waitsOn === null)).toBe(true);
    expect(body.stays.map((t) => t.key)).toEqual(['S-2']);
    expect(body.stuck).toEqual([]);
    expect(body.cuts).toEqual([]);
    expect(body.whole).toBe(false);
    expect(body.stamp).toBe('demo');
  });

  it('counts a ticket below the epic in the path as blocked, and answers for the epic', async () => {
    const { body } = await readFrom<SplitPlan>(state, '/api/issues/S-1/split');

    expect(body.key).toBe('E-1');
    expect(body.moves.map((t) => t.key)).toEqual(['S-1', 'T-1']);
  });

  it('keeps back what is sent as staying', async () => {
    const { body } = await readFrom<SplitPlan>(state, '/api/issues/E-1/split?blocked=S-1&stays=T-1');

    expect(body.moves.map((t) => t.key)).toEqual(['S-1']);
    expect(body.stays.map((t) => t.key)).toEqual(['T-1', 'S-2']); // in the sample's order
  });

  it('names who waits elsewhere and who waits on the epic', async () => {
    const { body } = await readFrom<SplitPlan>(state, '/api/issues/E-1/split?blocked=S-1');

    expect(body.elsewhere).toEqual([{ key: 'X-1', title: 'Elsewhere', waitsOn: 'S-1' }]);
    expect(body.waitOnEpic.map((w) => w.key)).toEqual(['W-1']);
  });

  it('lists criteria only where the ticket asked about has nothing under it', async () => {
    expect((await readFrom<SplitPlan>(state, '/api/issues/S-2/split')).body.criteria).toEqual([]);
    expect((await readFrom<SplitPlan>(state, '/api/issues/E-1/split')).body.criteria).toBeUndefined();
  });

  it('refuses a name that is not an open ticket under the epic', async () => {
    expect((await readFrom<SplitPlan>(state, '/api/issues/E-1/split?blocked=S-3')).status).toBe(400);
    expect((await readFrom<SplitPlan>(state, '/api/issues/E-1/split?blocked=X-1')).status).toBe(400);
  });

  it('is whole where nothing is done and nothing would stay, and answers for any ticket', async () => {
    const alone = { ...blankState(), issues: issuesOf([{ key: 'E-2', type: 'epic', title: 'Empty', statusId: COLUMN.todo }]) };

    const { status, body } = await readFrom<SplitPlan>(alone, '/api/issues/E-2/split');

    expect(status).toBe(200);
    expect(body.whole).toBe(true);
    expect(body.title).toBeNull();
    expect((await readFrom(state, '/api/issues/NOPE-1/split')).status).toBe(404);
  });
});

describe('the single issue read says why a ticket is stuck', () => {
  it('names a person’s own work its parent does not share, and nothing else', async () => {
    const stuck = async (key: string) => (await readFrom<Issue>(state, `/api/issues/${key}`)).body.stuck;

    expect(await stuck('S-1')).toEqual(expect.any(String));
    expect(await stuck('T-1')).toBeNull(); // its parent shares the reason
    expect(await stuck('S-2')).toBeNull();
    expect(await stuck('E-1')).toBeNull();
    expect(await stuck('S-3')).toBeNull(); // done
  });
});
