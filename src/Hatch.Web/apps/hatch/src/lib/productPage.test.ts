import { describe, expect, it } from 'vitest';
import {
  chartPath,
  costRows,
  draftSummary,
  idInPath,
  levelByWeek,
  linePath,
  nextLevelsPath,
  numbersByWeek,
  productPagePath,
  tabInAddress,
  weekEnds,
  withTab,
} from './productPage';
import type { AreaNumber, ProjectEvent } from '../types';

const NOW = new Date('2031-03-29T12:00:00Z');

const change = (at: string, to: number, kind = 'level_changed'): ProjectEvent => ({
  id: 1,
  projectId: 1,
  areaId: 1,
  capabilityId: null,
  actor: 'board',
  kind,
  payload: { to },
  at,
});

const reading = (name: string, day: string, value: number): AreaNumber => ({
  areaId: 1,
  name,
  day,
  value,
  postedBy: 'ci',
  postedAt: `${day}T09:00:00Z`,
});

describe('productPagePath', () => {
  it('is the area\u2019s own address, with the scope on it where there is one', () => {
    expect(productPagePath(7, [])).toBe('/readiness/products/7');
    expect(productPagePath(7, ['AER', 'FIL'])).toBe('/readiness/products/7?scope=AER,FIL');
  });
});

describe('chartPath', () => {
  it('opens the chart at the area, with the scope', () => {
    expect(chartPath(7, [])).toBe('/portfolio?view=report&area=7');
    expect(chartPath(7, ['AER'])).toBe('/portfolio?view=report&area=7&scope=AER');
  });
});

describe('tabInAddress', () => {
  it('reads Overview for none or a stranger, and the named tab otherwise', () => {
    expect(tabInAddress(new URLSearchParams())).toBe('overview');
    expect(tabInAddress(new URLSearchParams('tab=money'))).toBe('overview');
    expect(tabInAddress(new URLSearchParams('tab=cost'))).toBe('cost');
  });

  it('is written back, with Overview naming none', () => {
    expect(withTab(new URLSearchParams('scope=AER'), 'history').toString()).toBe('scope=AER&tab=history');
    expect(withTab(new URLSearchParams('scope=AER&tab=history'), 'overview').toString()).toBe('scope=AER');
  });
});

describe('idInPath', () => {
  it('takes a positive whole number alone', () => {
    expect(idInPath('12')).toBe(12);
    for (const value of [undefined, '0', '-1', '1.5', 'abc']) expect(idInPath(value)).toBeUndefined();
  });
});

describe('weekEnds', () => {
  it('ends a week apart, the last one now', () => {
    expect(weekEnds(NOW, 3).map((t) => new Date(t).toISOString().slice(0, 10))).toEqual(['2031-03-15', '2031-03-22', '2031-03-29']);
  });
});

describe('levelByWeek', () => {
  it('holds each level until the next change, with nothing before the first and no other event read', () => {
    const events = [change('2031-03-25T00:00:00Z', 5), change('2031-03-18T00:00:00Z', 3), change('2031-03-20T00:00:00Z', 9, 'goal_set')];
    expect(levelByWeek(events, NOW, 4)).toEqual([null, null, 3, 5]);
  });
});

describe('numbersByWeek', () => {
  it('carries each name\u2019s last reading forward, by name, with nothing before the first', () => {
    const rows = [reading('visits', '2031-03-16', 10), reading('visits', '2031-03-28', 14), reading('orders', '2031-01-01', 2)];
    expect(numbersByWeek(rows, NOW, 3)).toEqual([
      { name: 'orders', values: [2, 2, 2] },
      { name: 'visits', values: [null, 10, 14] },
    ]);
  });
});

describe('linePath', () => {
  it('breaks at a null, and draws a lone point as a dash a step long, cut at the edge', () => {
    expect(linePath([0, 10, null, 5, null], 40, 10)).toBe('M0 10L10 0M25 5H35');
    expect(linePath([null, null, 5], 40, 10)).toBe('M30 0H40');
    expect(linePath([null, null], 40, 10)).toBe('');
  });

  it('keeps to the domain given, and draws a flat line down the middle where there is no span', () => {
    expect(linePath([0, 9], 10, 9, [0, 9])).toBe('M0 9L10 0');
    expect(linePath([0, 0], 10, 10)).toBe('M0 5L10 5');
  });
});

describe('costRows', () => {
  it('lists the levels highest first, under the scale\u2019s names, and the part with no level last', () => {
    const cost = {
      spentUsd: 6,
      unpricedSessions: 1,
      byLevel: [
        { level: 2, spentUsd: 1, unpricedSessions: 0 },
        { level: 5, spentUsd: 2, unpricedSessions: 1 },
        { level: null, spentUsd: 3, unpricedSessions: 0 },
      ],
    };
    const levels = [{ level: 2, name: 'Concept', stage: 'Concept', meaning: '', proof: '' }];
    expect(costRows(cost, levels).map((r) => r.name)).toEqual(['5', '2 Concept', 'No level']);
  });
});

describe('the next levels page', () => {
  it('has an address of its own under the area, with the scope on it', () => {
    expect(nextLevelsPath(7, [])).toBe('/readiness/products/7/next-levels');
    expect(nextLevelsPath(7, ['HA', 'AER'])).toMatch(/^\/readiness\/products\/7\/next-levels\?scope=HA(,|%2C)AER$/);
  });

  it('says how many drafts there are and at which levels', () => {
    expect(draftSummary([])).toBeNull();
    expect(draftSummary([{ level: 5, count: 1 }], 'TRL')).toBe('1 draft at TRL 5');
    expect(draftSummary([{ level: 6, count: 1 }, { level: 5, count: 2 }])).toBe('2 drafts at Level 5, 1 at Level 6');
  });
});
