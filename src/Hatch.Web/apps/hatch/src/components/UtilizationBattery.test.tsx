import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { UtilizationBattery } from './UtilizationBattery';
import { batteryLabel } from '../lib/utilization';
import type { Utilization } from '../types';

/* No DOM here, so this is structural - react-dom/server, the way
   AttentionPanel.test.tsx reads. */
const NOW = new Date('2026-09-07T08:00:00Z');
const at = (msFromNow: number) => new Date(NOW.getTime() + msFromNow).toISOString();

const reading = (over: Partial<Utilization> = {}): Utilization => ({
  state: 'ok',
  readAt: at(0),
  receivedAt: at(0),
  limits: [{ window: 'session', label: 'Session', percent: 17, resetsAt: at(90 * 60_000) }],
  runners: [],
  ...over,
});

const render = (compact?: boolean): string =>
  renderToStaticMarkup(<UtilizationBattery reading={reading()} now={NOW} onOpen={() => {}} compact={compact} />);

describe('UtilizationBattery', () => {
  it('draws the glyph and the figure by default', () => {
    const html = render();
    expect(html).toContain('hatch-battery-glyph');
    expect(html).toContain('hatch-battery-percent');
    expect(html).not.toContain('hatch-battery-compact');
  });

  it('draws the glyph alone, with no figure, when compact', () => {
    const html = render(true);
    expect(html).toContain('hatch-battery hatch-battery-compact');
    expect(html).toContain('hatch-battery-glyph');
    expect(html).not.toContain('hatch-battery-percent');
  });

  it('keeps its colour, its name and its tooltip when compact', () => {
    const label = batteryLabel(reading(), NOW);
    const compact = render(true);
    expect(compact).toContain(`aria-label="${label}"`);
    expect(compact).toContain(`title="${label}"`);
    expect(compact).toContain('aria-haspopup="dialog"');
    expect(compact).toContain('--usage-color');
  });

  it('is not drawn at all without a reading', () => {
    expect(renderToStaticMarkup(<UtilizationBattery reading={null} now={NOW} onOpen={() => {}} compact />)).toBe('');
  });
});
