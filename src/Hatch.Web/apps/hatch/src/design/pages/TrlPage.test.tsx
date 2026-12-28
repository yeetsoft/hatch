import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ThemeProvider } from '@hatch/ui';
import { SECTIONS } from '../sections';
import { TrlPage } from './TrlPage';

/* A static render, as IssueTypesPage.test.tsx does: this holds what the page
   draws. How it looks is for the driver. */
const html = renderToStaticMarkup(
  <ThemeProvider>
    <TrlPage />
  </ThemeProvider>,
);

describe('TrlPage', () => {
  it('names every stage token', () => {
    for (const stage of ['concept', 'prototype', 'beta', 'live']) {
      expect(html).toContain(`>--trl-${stage}<`);
      expect(html).toContain(`>--trl-${stage}-ink<`);
    }
    expect(html).toContain('>--trl-empty<');
  });

  it('draws the four bands', () => {
    expect(html.match(/class="hatch-trl-band hatch-trl-band--/g)).toHaveLength(4);
  });

  it('draws a bar in each stage and an empty one', () => {
    const bars = html.split('class="hatch-trl-bar"').slice(1);

    expect(bars).toHaveLength(8);
    ['concept', 'prototype', 'beta', 'live'].forEach((stage, i) => expect(bars[i]).toContain(`__cell--${stage}`));
    expect(bars[4]).not.toContain('__cell--');
  });

  it('draws a bar with its goal ahead, past its day and met', () => {
    const bars = html.split('class="hatch-trl-bar"').slice(1);
    const [ahead, past, met] = bars.slice(5);

    expect(ahead.match(/hatch-trl-bar__cell--gap/g)).toHaveLength(2);
    expect(ahead).toContain('hatch-trl-bar__cell--goal"');
    expect(ahead).not.toContain('--goal-past');
    expect(past).toContain('hatch-trl-bar__cell--goal hatch-trl-bar__cell--goal-past');
    expect(met).toContain('hatch-trl-bar__cell--goal hatch-trl-bar__cell--goal-met');
    expect(met).not.toContain('--gap');
    expect(html).toContain('goal 7 by 30 June');
  });

  it('draws the five dots, small and numbered, each with its words', () => {
    const cells = html.split('class="design-trl-dot-cell"').slice(1);

    expect(cells).toHaveLength(5);
    expect(html.match(/class="hatch-trl-dot /g)).toHaveLength(5);
    expect(html.match(/class="hatch-capability-dot /g)).toHaveLength(5);
    expect(cells[1]).toContain('<span>Stopped holding</span>');
  });

  it('is listed in the gallery, straight after Issue types', () => {
    const slugs = SECTIONS.map((section) => section.slug);

    expect(slugs.indexOf('trl')).toBe(slugs.indexOf('issue-types') + 1);
  });
});
