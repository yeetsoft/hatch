import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AttentionContext } from '../lib/useAttentionContext';
import { TrainsButton, TrainsControl } from './TrainsControl';
import type { Attention } from '../types';

const LABEL = 'Open the merge trains - what merges next in each project, and who drives it';

describe('TrainsButton', () => {
  it('draws the glyph alone by default, with the tooltip word for word as its name', () => {
    const html = renderToStaticMarkup(<TrainsButton onOpen={() => {}} />);

    expect(html).toContain('hatch-trains-control');
    expect(html).toContain(`title="${LABEL}"`);
    expect(html).toContain(`aria-label="${LABEL}"`);
    expect(html).toContain('aria-haspopup="dialog"');
    expect(html).not.toContain('Merge trains');
  });

  it('draws the mockup glyph: a body, a band, two lamps, two legs', () => {
    const html = renderToStaticMarkup(<TrainsButton onOpen={() => {}} />);

    expect(html).toContain('<rect x="5" y="3" width="14" height="14" rx="3"></rect>');
    expect(html).toContain('d="M5 11h14"');
    expect(html).toContain('d="M8.5 14h.01M15.5 14h.01"');
    expect(html).toContain('d="M8 17l-2 4M16 17l2 4"');
  });

  it('writes its name beside the glyph when named, keeping the label', () => {
    const html = renderToStaticMarkup(<TrainsButton onOpen={() => {}} named />);

    expect(html).toContain('<span class="hatch-control-name">Merge trains</span>');
    expect(html).toContain(`aria-label="${LABEL}"`);
  });
});

describe('TrainsButton pip', () => {
  const attentionOf = (over: Partial<Attention>): Attention => ({
    reviews: [],
    inReviewWithoutPullRequest: 0,
    questions: [],
    conflicts: [],
    reviewsHeldBack: 0,
    ...over,
  });

  const draw = (attention: Attention | null, named = false) =>
    renderToStaticMarkup(
      <AttentionContext.Provider value={{ attention, reload: async () => {} }}>
        <TrainsButton onOpen={() => {}} named={named} />
      </AttentionContext.Provider>,
    );

  it('wears a red pip and says one train stands, in its tooltip and its name for a screen reader', () => {
    const html = draw(attentionOf({ standingTrains: ['AER'] }));

    expect(html).toContain('<span class="hatch-trains-pip" aria-hidden="true"></span>');
    expect(html).toContain(`title="${LABEL} - 1 train is standing"`);
    expect(html).toContain(`aria-label="${LABEL} - 1 train is standing"`);
  });

  it('counts the trains that stand', () => {
    expect(draw(attentionOf({ standingTrains: ['AER', 'HA', 'OPS'] }))).toContain(`aria-label="${LABEL} - 3 trains are standing"`);
  });

  it('wears the same pip when named, on a phone', () => {
    const html = draw(attentionOf({ standingTrains: ['AER'] }), true);

    expect(html).toContain('hatch-trains-pip');
    expect(html).toContain('<span class="hatch-control-name">Merge trains</span>');
  });

  it('wears none, and keeps its label as it was, for an empty list, an absent field, a stalled train alone, or no attention', () => {
    for (const attention of [
      attentionOf({ standingTrains: [] }),
      attentionOf({}),
      attentionOf({
        trainStalled: [{ projectKey: 'AER', projectName: 'Aerie', passedOverRunner: 'a', electedRunner: null, headKey: 'AER-1', at: '2026-12-16T12:00:00Z', reason: null }],
      }),
      null,
    ]) {
      const html = draw(attention);

      expect(html).not.toContain('hatch-trains-pip');
      expect(html).toContain(`aria-label="${LABEL}"`);
      expect(html).toContain(`title="${LABEL}"`);
    }
  });
});

describe('TrainsControl', () => {
  const draw = (bare?: boolean) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <TrainsControl projects={new Map()} bare={bare} />
      </MemoryRouter>,
    );

  it('draws its button, and no dialog while closed', () => {
    const html = draw();

    expect(html).toContain('hatch-trains-control');
    expect(html).not.toContain('role="dialog"');
  });

  it('draws no button when bare, for a phone that keeps it in the Filters section', () => {
    const html = draw(true);

    expect(html).not.toContain('hatch-trains-control');
    expect(html).not.toContain('<button');
  });
});
