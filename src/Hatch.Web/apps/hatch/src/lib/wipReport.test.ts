import { describe, expect, it } from 'vitest';
import type { WipReportSlice, WipReportSliceStep } from '../types';
import { CHART_UNITS, type Scale } from './timeline';
import {
  areaPath,
  chartLabel,
  hoverLines,
  idleBars,
  idleTop,
  isEmpty,
  limitPath,
  plotTop,
  sliceTitle,
  stepIndexAt,
  stepSlots,
} from './wipReport';

const sliceStep = (load: number, parked: number, limit: number | null = null, extra: Partial<WipReportSliceStep> = {}): WipReportSliceStep => ({
  load,
  parked,
  limit,
  perRunner: null,
  runners: null,
  atLimit: false,
  ...extra,
});

const scale: Scale = { from: Date.parse('2026-12-15T00:00:00Z'), to: Date.parse('2026-12-16T00:00:00Z') };

describe('sliceTitle', () => {
  it('pluralises and capitalises', () => {
    expect(sliceTitle(['story', 'bug'])).toBe('Stories, bugs, and work tickets');
    expect(sliceTitle(['epic'])).toBe('Epics and work tickets with children');
  });
});

describe('plotTop', () => {
  it('is the larger of the tallest stack and the limit, rounded up', () => {
    expect(plotTop({ steps: [sliceStep(1, 1.4), sliceStep(0, 1)] })).toBe(3);
    expect(plotTop({ steps: [sliceStep(1, 1, 7)] })).toBe(7);
  });

  it('is never below 1, even with no steps', () => {
    expect(plotTop({ steps: [] })).toBe(1);
  });
});

describe('stepSlots and stepIndexAt', () => {
  const report = {
    steps: [
      { start: '2026-12-15T00:00:00Z', end: '2026-12-15T12:00:00Z', idleRunners: 0 },
      { start: '2026-12-15T12:00:00Z', end: '2026-12-16T00:00:00Z', idleRunners: 0 },
    ],
  };

  it('gives each step its own flat run from xOf(start) to xOf(end)', () => {
    const slots = stepSlots(report, scale);

    expect(slots).toEqual([
      { x: 0, width: 50 },
      { x: 50, width: 50 },
    ]);
  });

  it('finds the slot an x falls in, clamped to the pane', () => {
    const slots = stepSlots(report, scale);

    expect(stepIndexAt(slots, 10)).toBe(0);
    expect(stepIndexAt(slots, 60)).toBe(1);
    expect(stepIndexAt(slots, -5)).toBe(0);
    expect(stepIndexAt(slots, CHART_UNITS + 5)).toBe(1);
  });

  it('is null with no steps', () => {
    expect(stepIndexAt([], 10)).toBeNull();
  });
});

describe('areaPath', () => {
  const slots = [
    { x: 0, width: 50 },
    { x: 50, width: 50 },
  ];

  it('is empty with no slots', () => {
    expect(areaPath([], [], 10, 100, 50)).toBe('');
  });

  it('draws a flat run per slot and closes on the baseline', () => {
    const d = areaPath([5, 10], slots, 10, 100, 50);

    expect(d.startsWith('M0,25')).toBe(true);
    expect(d).toContain('L50,25');
    expect(d).toContain('L50,0');
    expect(d).toContain('L100,0');
    expect(d.endsWith('L100,50 L0,50 Z')).toBe(true);
  });
});

describe('limitPath', () => {
  const slots = [
    { x: 0, width: 25 },
    { x: 25, width: 25 },
    { x: 50, width: 25 },
    { x: 75, width: 25 },
  ];

  const slice = (limits: (number | null)[]): Pick<WipReportSlice, 'steps'> => ({
    steps: limits.map((limit) => sliceStep(0, 0, limit)),
  });

  it('is empty when no step sets a limit', () => {
    expect(limitPath(slice([null, null]), slots, 10, 100, 50)).toBe('');
  });

  it('breaks wherever a step sets none', () => {
    const d = limitPath(slice([4, null, 4, 4]), slots, 4, 100, 50);
    const runs = d.split(' M');

    expect(runs).toHaveLength(2);
  });

  it('steps, rather than slopes, where the limit changes mid-window', () => {
    const d = limitPath(slice([4, 8]), slots, 8, 100, 50);

    // A vertical riser at the boundary: the same x (25) at both the old and
    // the new value's y.
    expect(d).toContain('L25,25');
    expect(d).toContain('L25,0');
  });
});

describe('idleBars and idleTop', () => {
  const steps = [
    { start: 'a', end: 'b', idleRunners: 1 },
    { start: 'b', end: 'c', idleRunners: 3 },
  ];
  const slots = [
    { x: 0, width: 50 },
    { x: 50, width: 50 },
  ];

  it('scales to its own tallest step', () => {
    expect(idleTop(steps)).toBe(3);

    const bars = idleBars(steps, slots, 100, 30);

    expect(bars[0]).toEqual({ x: 0, width: 50, height: 10, value: 1 });
    expect(bars[1]).toEqual({ x: 50, width: 50, height: 30, value: 3 });
  });

  it('is never below 1 with every step idle-free', () => {
    expect(idleTop([{ start: 'a', end: 'b', idleRunners: 0 }])).toBe(1);
  });
});

describe('hoverLines', () => {
  it('says load, parked, the limit, and idle runners', () => {
    const lines = hoverLines(sliceStep(2, 1, 4), 3);

    expect(lines).toEqual(['Load: 2', 'Exempt: 1', 'Limit: 4', 'Idle runners: 3']);
  });

  it('says none for a step with no limit', () => {
    expect(hoverLines(sliceStep(1, 0, null), 0)[2]).toBe('Limit: none');
  });

  it('says how a multiple was reached when perRunner is set', () => {
    const lines = hoverLines(sliceStep(2, 0, 6, { perRunner: 2, runners: 3 }), 0);

    expect(lines[2]).toBe('Limit: 6 (2 × 3 runners)');
  });

  it('reads at the limit when atLimit is set', () => {
    const lines = hoverLines(sliceStep(4, 0, 4, { atLimit: true }), 0);

    expect(lines[2]).toBe('Limit: 4 - at the limit');
  });
});

describe('isEmpty', () => {
  it('is empty with no slices', () => {
    expect(isEmpty({ slices: [], steps: [{ start: 'a', end: 'b', idleRunners: 0 }] })).toBe(true);
  });

  it('is empty with no steps', () => {
    expect(isEmpty({ slices: [{ types: ['epic'], steps: [] }], steps: [] })).toBe(true);
  });

  it('is not empty with both', () => {
    expect(
      isEmpty({
        slices: [{ types: ['epic'], steps: [sliceStep(1, 0)] }],
        steps: [{ start: 'a', end: 'b', idleRunners: 0 }],
      }),
    ).toBe(false);
  });
});

describe('chartLabel', () => {
  it('names the slice and its peak alone with no limit ever set', () => {
    expect(chartLabel({ types: ['story', 'bug'], steps: [sliceStep(2, 1, null)] })).toBe('Stories, bugs, and work tickets, peaking at 3');
  });

  it('names the newest limit, how a multiple was reached, and that a step sat at it', () => {
    const label = chartLabel({
      types: ['epic'],
      steps: [sliceStep(2, 0, 4), sliceStep(4, 0, 6, { perRunner: 2, runners: 3, atLimit: true })],
    });

    expect(label).toBe('Epics and work tickets with children, peaking at 4, limit 6 (2 × 3 runners), at the limit');
  });
});
