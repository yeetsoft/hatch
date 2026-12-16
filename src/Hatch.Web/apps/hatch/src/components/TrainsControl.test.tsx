import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { TrainsButton, TrainsControl } from './TrainsControl';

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
