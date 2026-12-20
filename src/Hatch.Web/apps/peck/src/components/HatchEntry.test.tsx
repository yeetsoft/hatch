import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { HatchEntry, HatchLink } from './HatchEntry';

describe('<HatchLink> in a browser tab', () => {
  const markup = renderToStaticMarkup(<HatchLink standalone={false} />);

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

describe('<HatchLink> in an installed Peck', () => {
  const markup = renderToStaticMarkup(<HatchLink standalone />);

  it('still goes to the board', () => {
    expect(markup).toContain('href="/"');
  });

  it('opens outside Peck\'s window, without handing the page its opener', () => {
    expect(markup).toContain('target="_blank"');
    expect(markup).toContain('rel="noopener noreferrer"');
  });

  it('says where it goes, in its name and its title', () => {
    expect(markup).toContain('aria-label="Hatch, opens in the browser"');
    expect(markup).toContain('title="Hatch, opens in the browser"');
  });

  it('carries no current state', () => {
    expect(markup).not.toContain('aria-current');
  });
});

describe('<HatchEntry>', () => {
  it('is the plain anchor under the server snapshot', () => {
    const markup = renderToStaticMarkup(<HatchEntry />);
    expect(markup).toMatch(/^<a href="\/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch">/);
    expect(markup).not.toContain('target=');
  });
});

describe('<HatchEntry size>', () => {
  it('draws the mark at 28 unless asked for another size', () => {
    expect(renderToStaticMarkup(<HatchEntry />)).toMatch(/<svg[^>]*width="28" height="28"/);
    expect(renderToStaticMarkup(<HatchEntry size={20} />)).toMatch(/<svg[^>]*width="20" height="20"/);
  });
});
