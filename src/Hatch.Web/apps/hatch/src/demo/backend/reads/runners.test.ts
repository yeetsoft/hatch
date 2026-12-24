import { describe, expect, it } from 'vitest';
import type { Part, Runner } from '../../../types';
import { resolveSample } from '../../sample';
import { runners as sampleRunners } from '../../sample/runners';
import { blankState, HOUR, NOW, readFrom } from './smallState';

const nimbus = resolveSample(sampleRunners, NOW).find((runner) => runner.name === 'Nimbus')!;
const live = nimbus.sessions![0];
const ended = {
  ...live,
  id: 2,
  state: 'running' as const,
  startedAt: new Date(NOW.getTime() - 9 * HOUR).toISOString(),
  lastSeenAt: new Date(NOW.getTime() - 8 * HOUR).toISOString(),
  endedAt: new Date(NOW.getTime() - 8 * HOUR).toISOString(),
  claimKey: null,
  claimStatus: null,
};

const state = { ...blankState(), runners: [{ ...nimbus, sessions: [live, ended] }] };

describe('GET /api/runners', () => {
  it('leaves out the ended sessions when asked ended=false, and keeps the row', async () => {
    const { body } = await readFrom<Runner[]>(state, '/api/runners?live=true&ended=false');
    expect(body.map((runner) => runner.name)).toEqual(['Nimbus']);
    expect(body[0].sessions?.map((session) => session.id)).toEqual([live.id]);
    expect(body[0].lastSeenAt).toBe(nimbus.lastSeenAt);
  });

  it('lists every session without the flag', async () => {
    const { body } = await readFrom<Runner[]>(state, '/api/runners?live=true');
    expect(body[0].sessions?.map((session) => session.id)).toEqual([live.id, ended.id]);
  });
});

describe('GET /api/parts/board', () => {
  it('names the demo runner whose session takes no passes', async () => {
    const { body } = await readFrom<Part>(state, '/api/parts/board');
    expect(body.runner).toBe('Nimbus');
    expect(body.state?.on).toBe(false);
    expect(live.passes).toBe(false);
    expect(live.passesWhy).toBeTruthy();
  });
});

describe('GET /api/runners/{name}', () => {
  it('answers one runner with every session it has had', async () => {
    const { body } = await readFrom<Runner>(state, '/api/runners/Nimbus');
    expect(body.name).toBe('Nimbus');
    expect(body.sessions?.map((session) => session.id)).toEqual([live.id, ended.id]);
  });

  it('says so when there is no such runner', async () => {
    const { status } = await readFrom<unknown>(state, '/api/runners/Nobody');
    expect(status).toBe(404);
  });
});
