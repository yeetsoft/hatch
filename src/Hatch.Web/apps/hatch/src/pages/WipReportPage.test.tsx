import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { WipReport, WipReportSliceStep } from '../types';
import { WipReportBody } from './WipReportPage';

const NOW = new Date('2026-12-16T12:00:00Z');

const sliceStep = (load: number, parked: number, limit: number | null = null): WipReportSliceStep => ({
  load,
  parked,
  limit,
  perRunner: null,
  runners: null,
  atLimit: false,
});

function answer(over: Partial<WipReport> = {}): WipReport {
  return {
    from: '2026-12-09T12:00:00Z',
    to: '2026-12-16T12:00:00Z',
    stepMinutes: 1440,
    steps: [
      { start: '2026-12-15T12:00:00Z', end: '2026-12-16T12:00:00Z', idleRunners: 2 },
    ],
    slices: [{ types: ['story', 'bug'], steps: [sliceStep(2, 1, 4)] }],
    ...over,
  };
}

function render(a: WipReport): string {
  return renderToStaticMarkup(<WipReportBody answer={a} offsetMinutes={0} now={NOW} onFrame={() => {}} />);
}

describe('WipReportBody', () => {
  it('says so, and draws nothing, with no slice at all', () => {
    const html = render(answer({ slices: [] }));

    expect(html).not.toContain('<svg');
    expect(html).toContain('No WIP slices are set.');
  });

  it('says so, and draws nothing, with no step at all', () => {
    const html = render(answer({ steps: [] }));

    expect(html).not.toContain('<svg');
    expect(html).toContain('No WIP slices are set.');
  });

  it('draws the chart and names the window', () => {
    const html = render(answer());

    expect(html).toContain('hatch-wip-report');
    expect(html).toContain('9 Dec to 16 Dec');
  });

  it('says the limits and columns shown are today’s', () => {
    const html = render(answer());

    expect(html).toContain('today');
  });
});
