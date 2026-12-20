import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { HatchEntry } from './HatchEntry';

describe('<HatchEntry>', () => {
  const markup = renderToStaticMarkup(<HatchEntry />);

  it('is a plain anchor to the board, named and titled Hatch', () => {
    expect(markup).toMatch(/^<a href="\/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch">/);
  });

  it('opens no new tab and carries no current state', () => {
    expect(markup).not.toContain('target=');
    expect(markup).not.toContain('rel=');
    expect(markup).not.toContain('aria-current');
  });

  it('holds the mark, hidden from a screen reader', () => {
    expect(markup).toMatch(/<svg[^>]*aria-hidden="true"[^>]*>/);
  });

  it('names no hex colour', () => {
    expect(markup).not.toMatch(/#[0-9a-fA-F]{3,6}/);
  });
});

describe('<HatchEntry size>', () => {
  it('draws the mark at 28 unless asked for another size', () => {
    expect(renderToStaticMarkup(<HatchEntry />)).toMatch(/<svg[^>]*width="28" height="28"/);
    expect(renderToStaticMarkup(<HatchEntry size={20} />)).toMatch(/<svg[^>]*width="20" height="20"/);
  });
});
