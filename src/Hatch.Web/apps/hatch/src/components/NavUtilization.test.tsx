import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { NavUtilization } from './NavUtilization';
import { barShape } from '../lib/barFold';
import { BarFoldContext } from '../lib/useBarFold';
import type { BarFoldValue } from '../lib/useBarFold';
import type { Utilization } from '../types';

/* No DOM here, so this is structural. The modal is mocked to a marker: what is
   asked of it here is that it is drawn, and that the bar's fold decides whether
   it is open - not what it says inside. */
const NOW = new Date('2026-09-07T08:00:00Z');
const state = vi.hoisted(() => ({ reading: null as unknown }));

vi.mock('../lib/useUtilizationContext', () => ({
  useUtilizationContext: () => ({ reading: state.reading, refresh: () => Promise.resolve(), now: NOW }),
}));

vi.mock('./UtilizationModal', () => ({
  UtilizationModal: ({ open }: { open: boolean }) => <div data-modal={open ? 'open' : 'shut'} />,
}));

const reading: Utilization = {
  state: 'ok',
  readAt: NOW.toISOString(),
  receivedAt: NOW.toISOString(),
  limits: [{ window: 'session', label: 'Session', percent: 17, resetsAt: new Date(NOW.getTime() + 90 * 60_000).toISOString() }],
  runners: [],
};

const fold = (over: Partial<BarFoldValue> = {}): BarFoldValue => ({
  ...barShape(0),
  step: 0,
  setStep: () => {},
  usageOpen: false,
  setUsageOpen: () => {},
  attentionOpen: false,
  setAttentionOpen: () => {},
  ...over,
});

const render = (r: Utilization | null, over: Partial<BarFoldValue> = {}, compact?: boolean): string => {
  state.reading = r;
  return renderToStaticMarkup(
    <BarFoldContext.Provider value={fold(over)}>
      <NavUtilization compact={compact} />
    </BarFoldContext.Provider>,
  );
};

describe('NavUtilization', () => {
  it('draws the battery and the shut modal, as it always did', () => {
    const html = render(reading);
    expect(html).toContain('class="hatch-battery"');
    expect(html).toContain('data-modal="shut"');
  });

  it('draws the small form when asked', () => {
    expect(render(reading, {}, true)).toContain('hatch-battery hatch-battery-compact');
  });

  it('draws nothing at all with no battery', () => {
    expect(render(null)).toBe('');
    expect(render(null, { batteryFolded: true })).toBe('');
  });

  it('draws no battery while folded, and keeps the modal drawn', () => {
    const html = render(reading, { batteryFolded: true });
    expect(html).not.toContain('hatch-battery');
    expect(html).toContain('data-modal="shut"');
  });

  it('opens the modal from the bar fold\'s state, folded or not', () => {
    expect(render(reading, { usageOpen: true })).toContain('data-modal="open"');
    expect(render(reading, { batteryFolded: true, usageOpen: true })).toContain('data-modal="open"');
  });
});
