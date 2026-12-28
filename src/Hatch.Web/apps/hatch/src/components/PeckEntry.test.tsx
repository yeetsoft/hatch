import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ThemeProvider, TopBar } from '@hatch/ui';
import { PeckEntry } from './PeckEntry';

let clockedInAt: number | null = null;
vi.mock('../lib/useClockedIn', () => ({ useClockedIn: () => clockedInAt }));

let peckOn = false;
vi.mock('../lib/usePeck', () => ({ usePeck: () => peckOn }));

function render(): string {
  return renderToStaticMarkup(
    <ThemeProvider>
      <TopBar appName="Hatch" homeLabel="Board" leading={<PeckEntry />} />
    </ThemeProvider>,
  );
}

const peckAnchor = (html: string) => html.match(/<a[^>]*href="\/peck\/"[^>]*>.*?<\/a>/)?.[0] ?? '';

describe('PeckEntry', () => {
  it('draws the Peck mark as a plain anchor to /peck/, named and titled Peck, with no word', () => {
    peckOn = true;
    try {
      const anchor = peckAnchor(render());
      expect(anchor, 'no Peck link').not.toBe('');
      expect(anchor).toContain('aria-label="Peck"');
      expect(anchor).toContain('title="Peck"');
      expect(anchor).toContain('<svg');
      expect(anchor).not.toContain('>Peck<');
      expect(anchor).not.toContain('aria-current');
      expect(anchor).not.toContain('hatch-menu__trigger--active');
      expect(anchor).not.toContain('target=');
      expect(anchor).not.toContain('rel=');
    } finally {
      peckOn = false;
    }
  });

  it('comes right after the logo link, and the clocked-in mark right after it', () => {
    peckOn = true;
    clockedInAt = Date.now() - (2 * 60 + 5) * 60_000 - 10_000;
    try {
      const html = render();
      const brand = html.indexOf('aria-label="Board"');
      const peck = html.indexOf('href="/peck/"');
      const clocked = html.indexOf('href="/peck/note"');
      expect(brand).toBeGreaterThan(-1);
      expect(peck).toBeGreaterThan(brand);
      expect(clocked).toBeGreaterThan(peck);
      const between = html.slice(peck, clocked);
      expect(between.match(/<a /g)).toHaveLength(1);
      const mark = html.match(/<a[^>]*href="\/peck\/note"[^>]*>.*?<\/a>/)![0];
      expect(mark).toContain('>Clocked in 2h 5m<');
      expect(mark).toContain('title="Write a note on your work session"');
      expect(mark).not.toContain('target=');
      expect(mark).not.toContain('rel=');
      expect(mark).not.toContain('aria-live');
    } finally {
      peckOn = false;
      clockedInAt = null;
    }
  });

  it('draws no clocked-in mark when nobody is clocked in', () => {
    peckOn = true;
    clockedInAt = null;
    try {
      const html = render();
      expect(peckAnchor(html)).not.toBe('');
      expect(html).not.toContain('/peck/note');
    } finally {
      peckOn = false;
    }
  });

  it('draws nothing while Peck is off', () => {
    peckOn = false;
    const html = render();
    expect(html).not.toContain('/peck/');
    expect(html).not.toContain('aria-label="Peck"');
  });
});
