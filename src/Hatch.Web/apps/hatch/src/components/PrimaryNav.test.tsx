import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { PrimaryNav } from './PrimaryNav';

vi.mock('../lib/useMe', () => ({
  useMe: () => ({ me: { kind: 'person', name: 'a', role: 'user' }, isAdmin: false }),
}));

let peckOn = false;
vi.mock('../lib/usePeck', () => ({ usePeck: () => peckOn }));

function renderAt(path: string): string {
  return renderToStaticMarkup(
    <MemoryRouter initialEntries={[path]}>
      <PrimaryNav tone="accent" />
    </MemoryRouter>,
  );
}

function searchLink(html: string): string {
  const match = html.match(/<a[^>]*href="\/search"[^>]*>.*?<\/a>/);
  if (!match) throw new Error('Search link not found');
  return match[0];
}

describe('PrimaryNav', () => {
  it('gives the Search link an aria-label and title of "Search", holding an svg and no visible text', () => {
    const link = searchLink(renderAt('/ballot'));
    expect(link).toContain('aria-label="Search"');
    expect(link).toContain('title="Search"');
    expect(link).toContain('<svg');
    expect(link).not.toContain('>Search<');
  });

  it('lights the Search link on /search and not elsewhere, by the same rule as the other links', () => {
    expect(searchLink(renderAt('/search'))).toContain('hatch-menu__trigger--active');
    expect(searchLink(renderAt('/ballot'))).not.toContain('hatch-menu__trigger--active');
  });

  it('draws Peck as a plain anchor to /peck/ while Peck is on, never lit and opening in the same window', () => {
    peckOn = true;
    try {
      const html = renderAt('/peck/');
      const match = html.match(/<a[^>]*href="\/peck\/"[^>]*>.*?<\/a>/);
      expect(match, 'no Peck link').not.toBeNull();
      expect(match![0]).toContain('>Peck<');
      expect(match![0]).not.toContain('hatch-menu__trigger--active');
      expect(match![0]).not.toContain('target=');
      expect(match![0]).not.toContain('rel=');
    } finally {
      peckOn = false;
    }
  });

  it('draws no link to /peck/ while Peck is off', () => {
    peckOn = false;
    const html = renderAt('/ambitions');
    expect(html).not.toContain('/peck/');
    expect(html).not.toContain('>Peck<');
  });

  it('no longer shows Ballot', () => {
    const html = renderAt('/ballot');
    expect(html).not.toContain('>Ballot<');
  });
});
