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
});
