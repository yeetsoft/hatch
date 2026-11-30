import { describe, expect, it } from 'vitest';
import { capabilityCount, comingRuns } from './reportComingUp';
import type { AmbitionReport, AmbitionReportComing } from '../types';

const coming = (over: Partial<AmbitionReportComing> = {}): AmbitionReportComing => ({
  key: 'HA-40',
  projectKey: 'HA',
  title: 'Pay by card',
  stage: 'ready',
  capabilities: 9,
  summary: 'Members pay at the till.',
  ...over,
});

const read = (...list: AmbitionReportComing[]) => ({ comingUp: list }) as unknown as AmbitionReport;

describe('the count', () => {
  it('says one in the singular and the rest in the plural', () => {
    expect(capabilityCount(1)).toBe('1 capability');
    expect(capabilityCount(9)).toBe('9 capabilities');
    expect(capabilityCount(0)).toBe('0 capabilities');
  });
});

describe('the runs for the client', () => {
  it('heads the two runs Ready to start and Being shaped, ready first', () => {
    const runs = comingRuns(
      read(coming({ key: 'HA-2', stage: 'shaping', capabilities: 0 }), coming({ key: 'HA-1' })),
      'client',
    );

    expect(runs.map((r) => r.heading)).toEqual(['Ready to start', 'Being shaped']);
    expect(runs.map((r) => r.items[0].key)).toEqual(['HA-1', 'HA-2']);
  });

  it('shows no key beside a title', () => {
    expect(comingRuns(read(coming()), 'client')[0].items[0].showKey).toBe(false);
  });
});

describe('the runs for the team', () => {
  it('heads them Ready and Shaping, with the key beside each title', () => {
    const runs = comingRuns(read(coming(), coming({ key: 'HA-2', stage: 'shaping' })), 'team');

    expect(runs.map((r) => r.heading)).toEqual(['Ready', 'Shaping']);
    expect(runs.every((r) => r.items.every((i) => i.showKey))).toBe(true);
  });
});

describe('what each run holds', () => {
  it('keeps the order the server gave inside a run', () => {
    const runs = comingRuns(read(coming({ key: 'HA-3' }), coming({ key: 'HA-1' }), coming({ key: 'HA-2' })), 'client');

    expect(runs[0].items.map((i) => i.key)).toEqual(['HA-3', 'HA-1', 'HA-2']);
  });

  it('leaves out a run with nothing in it', () => {
    expect(comingRuns(read(coming()), 'client').map((r) => r.heading)).toEqual(['Ready to start']);
    expect(comingRuns(read(coming({ stage: 'shaping' })), 'client').map((r) => r.heading)).toEqual(['Being shaped']);
  });

  it('gives no run at all where there is nothing coming', () => {
    expect(comingRuns(read(), 'client')).toEqual([]);
    expect(comingRuns(read(), 'team')).toEqual([]);
  });

  it('counts a ready ambition always, and one being shaped only where it has any', () => {
    const runs = comingRuns(
      read(
        coming({ capabilities: 1 }),
        coming({ key: 'HA-2', capabilities: 0 }),
        coming({ key: 'HA-3', stage: 'shaping', capabilities: 4 }),
        coming({ key: 'HA-4', stage: 'shaping', capabilities: 0 }),
      ),
      'client',
    );

    expect(runs[0].items.map((i) => i.count)).toEqual(['1 capability', '0 capabilities']);
    expect(runs[1].items.map((i) => i.count)).toEqual(['4 capabilities', null]);
  });
});
