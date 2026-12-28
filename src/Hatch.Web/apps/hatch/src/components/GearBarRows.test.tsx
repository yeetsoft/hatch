import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ThemeProvider, TopBar } from '@hatch/ui';
import { GearBarRows } from './GearBarRows';
import { attentionLabel } from '../lib/attention';
import { barShape } from '../lib/barFold';
import { BarFoldContext } from '../lib/useBarFold';
import type { BarFoldValue } from '../lib/useBarFold';
import { batteryLabel } from '../lib/utilization';
import type { Attention, Utilization } from '../types';

/* No DOM here, so this is structural, mocked the way NavAttention.test.tsx is.
   The rows sit in a TopBar so a Menu.Item has the menu around it it expects. */
const NOW = new Date('2026-09-07T08:00:00Z');
const state = vi.hoisted(() => ({ attention: null as unknown, reading: null as unknown }));

vi.mock('../lib/useAttentionContext', () => ({
  useAttentionContext: () => ({ attention: state.attention, reload: () => Promise.resolve() }),
}));

vi.mock('../lib/useUtilizationContext', () => ({
  useUtilizationContext: () => ({ reading: state.reading, refresh: () => Promise.resolve(), now: NOW }),
}));

const rows = (n: number) => Array.from({ length: n }, () => ({})) as never;

const attention = (over: Record<string, unknown> = {}): Attention =>
  ({
    reviews: [],
    inReviewWithoutPullRequest: 0,
    questions: [],
    conflicts: [],
    reviewsHeldBack: 0,
    ...over,
  }) as Attention;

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

const render = (
  a: Attention | null,
  r: Utilization | null,
  over: Partial<BarFoldValue> = {},
): string => {
  state.attention = a;
  state.reading = r;
  return renderToStaticMarkup(
    <MemoryRouter>
      <ThemeProvider>
        <BarFoldContext.Provider value={fold(over)}>
          <TopBar appName="Test" menuTop={<GearBarRows />} />
        </BarFoldContext.Provider>
      </ThemeProvider>
    </MemoryRouter>,
  );
};

const rowsOf = (html: string) => ({
  attention: html.includes('hatch-gear-attention'),
  usage: html.includes('hatch-gear-usage'),
});

const dots = (html: string): string[] =>
  [...html.matchAll(/hatch-attention-dot hatch-attention-dot-(\w+)/g)].map((m) => m[1]);

describe('GearBarRows', () => {
  it('draws no row, and no divider of its own, while nothing is folded', () => {
    const html = render(attention({ questions: rows(1) }), reading);
    expect(rowsOf(html)).toEqual({ attention: false, usage: false });
    // The panel's own divider is drawn only with \`menu\`, which this bar has none of.
    expect(html).not.toContain('hatch-menu__divider');
  });

  it('draws both rows, the attention row above the usage row, then a divider', () => {
    const html = render(attention(), reading, { batteryFolded: true, robotFolded: true });
    expect(rowsOf(html)).toEqual({ attention: true, usage: true });
    const attentionAt = html.indexOf('hatch-gear-attention');
    const usageAt = html.indexOf('hatch-gear-usage');
    const dividerAt = html.indexOf('hatch-menu__divider');
    expect(attentionAt).toBeLessThan(usageAt);
    expect(usageAt).toBeLessThan(dividerAt);
    expect(dividerAt).toBeLessThan(html.indexOf('<fieldset'));
  });

  it('draws the usage row alone while only the battery is folded', () => {
    const html = render(attention(), reading, { batteryFolded: true });
    expect(rowsOf(html)).toEqual({ attention: false, usage: true });
  });

  it('draws the attention row alone while only the robot is folded', () => {
    const html = render(attention(), reading, { robotFolded: true });
    expect(rowsOf(html)).toEqual({ attention: true, usage: false });
  });

  it('draws no usage row, and no divider for it, when no battery reports', () => {
    const html = render(attention(), null, { batteryFolded: true });
    expect(html).not.toContain('hatch-gear-usage');
    expect(html).not.toContain('hatch-menu__divider');
  });

  it('names the usage row for the battery and draws its square, glyph and percentage', () => {
    const html = render(attention(), reading, { batteryFolded: true });
    expect(html).toContain(`aria-label="${batteryLabel(reading, NOW)}"`);
    expect(html).toContain('hatch-gear-usage-square');
    expect(html).toContain('--usage-color');
    expect(html).toContain('hatch-battery-glyph');
    expect(html).toContain('>17%<');
    expect(html).not.toContain('hatch-battery-percent');
  });

  it('says the sentence as the attention row\'s words, with the dot in the worst colour', () => {
    const a = attention({ reviews: rows(2), questions: rows(3) });
    const html = render(a, null, { robotFolded: true });
    expect(html).toContain(`<span>${attentionLabel(a)}</span>`);
    expect(dots(html)).toEqual(['warn']);
  });

  it('draws a danger dot for a trunk build, even beside a question', () => {
    expect(dots(render(attention({ trunkBuilds: rows(1), questions: rows(1) }), null, { robotFolded: true }))).toEqual(['danger']);
  });

  it('draws no dot at rest, and says so in words', () => {
    const html = render(attention(), null, { robotFolded: true });
    expect(dots(html)).toEqual([]);
    expect(html).toContain('<span>Nothing is waiting on you</span>');
  });

  it('draws no robot lamp lit at rest', () => {
    expect(render(attention(), null, { robotFolded: true })).not.toContain('lit');
  });
});
