import { describe, expect, it } from 'vitest';
import type { TrainsRead } from '../../../types';
import { blankState, readFrom } from './smallState';

describe('GET /api/trains', () => {
  it('answers the demo project as a quiet train, with a driver where a runner drives it', async () => {
    const state = blankState();
    const { body } = await readFrom<TrainsRead>(state, '/api/trains');

    expect(body.trains.map((train) => train.project)).toEqual([state.project.key]);
    expect(body.trains[0].lamp).toBe('empty');
    expect(body.trains[0].approvedCount).toBe(0);
    expect(body.trains[0].reviewCount).toBe(0);
    expect(body.bounds.shareSeconds).toBe(5);
  });

  it('names the tests, and answers each runner once on each', async () => {
    const state = blankState();
    const { body } = await readFrom<TrainsRead>(state, '/api/trains');
    const { election } = body.trains[0];

    expect(body.tests.map((test) => test.name)).toEqual([
      'Heard from',
      'A loop',
      'Agent up',
      'Forge works',
      'Has a checkout',
      'May merge',
      'Not passed over',
    ]);
    expect(election.runners.map((runner) => runner.name)).toEqual(state.runners.map((runner) => runner.name));
    for (const runner of election.runners) expect(runner.checks).toHaveLength(body.tests.length);
    expect(election.watch.watching).toBe(false);
    // The demo takes no writes, so it offers no press it would have to refuse.
    expect(election.press.may).toBe(false);
    expect(election.press.refusal).toBe('The demo takes no changes, so nothing here can be pressed.');
  });
});
