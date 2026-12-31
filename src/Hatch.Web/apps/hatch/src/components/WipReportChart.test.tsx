import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { WipReportChart } from './WipReportChart';
import type { WipReport, WipReportSlice, WipReportSliceStep, WipReportStep } from '../types';

/* No DOM here, so this is structural - react-dom/server, as ActivityGraph.test.tsx
   reads. `renderToStaticMarkup` runs no effects, so the ResizeObserver-measured
   size never replaces the 600x200 fallback. */

const topStep = (idleRunners: number): WipReportStep => ({
  start: '2026-12-15T00:00:00Z',
  end: '2026-12-15T01:00:00Z',
  idleRunners,
});

const sliceStep = (load: number, parked: number, limit: number | null = null, extra: Partial<WipReportSliceStep> = {}): WipReportSliceStep => ({
  load,
  parked,
  limit,
  perRunner: null,
  runners: null,
  atLimit: false,
  ...extra,
});

const slice = (types: WipReportSlice['types'], steps: WipReportSliceStep[]): WipReportSlice => ({ types, steps });

const report = (steps: WipReportStep[], slices: WipReportSlice[]): WipReport => ({
  from: steps[0]?.start ?? '2026-12-15T00:00:00Z',
  to: steps[steps.length - 1]?.end ?? '2026-12-15T01:00:00Z',
  stepMinutes: 60,
  steps,
  slices,
});

const scale = { from: Date.parse('2026-12-15T00:00:00Z'), to: Date.parse('2026-12-15T02:00:00Z') };

const render = (answer: WipReport): string =>
  renderToStaticMarkup(<WipReportChart report={answer} scale={scale} offsetMinutes={0} onFrame={() => {}} locale="en-GB" />);

describe('WipReportChart', () => {
  it('draws a block per slice', () => {
    const html = render(
      report(
        [topStep(1), topStep(2)],
        [slice(['story', 'bug'], [sliceStep(2, 0, 4), sliceStep(3, 1, 4)]), slice(['epic'], [sliceStep(1, 0, 2), sliceStep(1, 0, 2)])],
      ),
    );

    expect(html.split('class="hatch-wip-report-block"').length - 1).toBe(2);
    expect(html).toContain('Stories, bugs, and work tickets');
    expect(html).toContain('Epics and work tickets with children');
  });

  it('draws no limit path when every step sets none', () => {
    const html = render(report([topStep(0), topStep(0)], [slice(['epic'], [sliceStep(1, 0, null), sliceStep(1, 0, null)])]));

    expect(html).not.toContain('hatch-wip-report-limit');
  });

  it('draws a limit path when a step sets one', () => {
    const html = render(report([topStep(0), topStep(0)], [slice(['story', 'bug'], [sliceStep(1, 0, 4), sliceStep(2, 0, 4)])]));

    expect(html).toContain('hatch-wip-report-limit');
  });

  it('draws the parked stripe pattern', () => {
    const html = render(report([topStep(0)], [slice(['epic'], [sliceStep(1, 1, 2)])]));

    expect(html).toContain('hatch-wip-report-stripe');
    expect(html).toMatch(/<pattern id="hatch-wip-stripes-epic"/);
  });

  it('carries no colour literal - every fill and stroke is a class or a pattern reference', () => {
    const html = render(report([topStep(0)], [slice(['epic'], [sliceStep(1, 1, 2)])]));

    expect(html).not.toMatch(/#[0-9a-f]{3,6}/i);
    expect(html).not.toMatch(/style="[^"]*(fill|stroke|background)\s*:/i);
  });

  it('names the peak alone when no step sets a limit', () => {
    const html = render(report([topStep(0)], [slice(['story', 'bug'], [sliceStep(2, 1, null)])]));

    expect(html).toContain('aria-label="Stories, bugs, and work tickets, peaking at 3"');
  });

  it('names how a multiple was reached, and that a step sat at it', () => {
    const html = render(
      report([topStep(3)], [slice(['epic'], [sliceStep(4, 0, 4, { perRunner: 2, runners: 2, atLimit: true })])]),
    );

    expect(html).toContain('aria-label="Epics and work tickets with children, peaking at 4, limit 4 (2 × 2 runners), at the limit"');
  });
});
