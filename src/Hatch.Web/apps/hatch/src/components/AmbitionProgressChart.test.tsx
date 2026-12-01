import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { AmbitionProgressChart } from './AmbitionProgressChart';
import type { AmbitionProgress } from '../types';

/* No DOM runner: the chart is rendered from props, so which marks it holds, what
   they say and their order are checked as text. Where they stand is
   lib/ambitionProgressChart's test; how they look is the driver case's. */

const progress = (over: Partial<AmbitionProgress> = {}): AmbitionProgress =>
  ({
    key: 'AER-1',
    startedAt: '2026-12-01T09:00:00Z',
    from: '2026-12-06T00:00:00Z',
    to: '2026-12-20T12:00:00Z',
    now: {
      scope: 4,
      delivered: 3,
      remaining: 1,
      likely: { from: '2026-12-29T12:00:00Z', to: '2027-01-02T12:00:00Z', basis: 'both' },
      reason: null,
      needs: null,
    },
    because: [],
    moved: null,
    deliveries: [
      { day: '2026-12-05', count: 1, capabilities: [], landed: [] },
      { day: '2026-12-12', count: 2, capabilities: [], landed: [] },
    ],
    scopeSteps: [
      { at: '2026-12-01T09:00:00Z', scope: 3 },
      { at: '2026-12-08T09:00:00Z', scope: 4 },
    ],
    capabilities: [{ id: 1, state: 'in-progress' }],
    ...over,
  }) as AmbitionProgress;

const render = (over: Partial<AmbitionProgress> = {}) =>
  renderToStaticMarkup(<AmbitionProgressChart progress={progress(over)} offsetMinutes={0} />);

const count = (html: string, what: string) => html.split(what).length - 1;

describe('AmbitionProgressChart', () => {
  const html = render();

  it('names the whole chart in one sentence', () => {
    expect(html).toContain(
      'role="img" aria-label="3 of 4 capabilities are delivered. Likely done 29 Dec – 2 Jan 2027, at the pace so far."',
    );
  });

  it('stretches one svg over the plot', () => {
    expect(count(html, '<svg')).toBe(1);
    expect(html).toContain('viewBox="0 0 100 100" preserveAspectRatio="none"');
  });

  it('lets the fan, the band, each step and the bar take focus, in that order', () => {
    const marks = [...html.matchAll(/class="hatch-ambition-chart__(range|finish|step|bar)[^"]*"[^>]*tabindex="0"/g)];

    expect(marks.map((m) => m[1])).toEqual(['range', 'finish', 'step', 'step', 'step', 'bar']);
  });

  it('gives each mark its tooltip’s words', () => {
    expect(html).toContain('aria-label="8 Dec: 1 capability added, 4 in scope"');
    expect(html).toContain('aria-label="12 Dec: 2 capabilities delivered, 3 Delivered in all"');
    expect(html).toContain('aria-label="Today: 3 Delivered, 1 In progress, of 4"');
  });

  it('writes the change beside its step, the numbers up the side and the legend', () => {
    expect(html).toContain('>+1 capability, 8 Dec</span>');
    expect(count(html, 'class="hatch-ambition-chart__tick"')).toBe(5);
    expect(count(html, '<li>')).toBe(6);
  });

  it('draws no fan and no band without a range', () => {
    const none = render({ now: { ...progress().now, likely: null, reason: 'too-early', needs: 2 } });

    expect(none).not.toContain('hatch-ambition-chart__fan');
    expect(none).not.toContain('hatch-ambition-chart__range');
    expect(none).not.toContain('hatch-ambition-chart__finish');
    expect(none).not.toContain('Likely range');
  });

  it('writes a cut range’s end date beside it', () => {
    const cut = render({
      now: { ...progress().now, likely: { from: '2027-05-01T12:00:00Z', to: '2027-07-14T12:00:00Z', basis: 'both' } },
    });

    expect(cut).toContain('hatch-ambition-chart__finish--cut');
    expect(cut).toContain('>to 14 Jul 2027</span>');
  });
});
