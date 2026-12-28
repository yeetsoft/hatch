import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import { MemoryRouter } from 'react-router-dom';

let startedAt: number | null = null;
vi.mock('../lib/useClockedIn', () => ({ useClockedIn: () => startedAt }));

import { ClockedInMark, ClockedInRow } from './ClockedInMark';

const render = (node: React.ReactNode) => renderToStaticMarkup(<MemoryRouter>{node}</MemoryRouter>);

describe('ClockedInMark', () => {
  it('is a plain anchor to the note form, named by its visible words', () => {
    startedAt = Date.now() - 65 * 60_000;
    const html = render(<ClockedInMark />);
    expect(html).toContain('href="/peck/note"');
    expect(html).toContain('hatch-clocked-in');
    expect(html).toContain('>Clocked in 1h 5m<');
    expect(html).not.toContain('target=');
    expect(html).not.toContain('aria-live');
  });

  it('draws nothing where nobody is clocked in', () => {
    startedAt = null;
    expect(render(<ClockedInMark />)).toBe('');
  });
});

describe('ClockedInRow', () => {
  it('is the row in the phone menu: an anchor to the note form with the same words', () => {
    startedAt = Date.now() - 5 * 60_000;
    const html = render(<ClockedInRow />);
    expect(html).toContain('href="/peck/note"');
    expect(html).toContain('Clocked in 0h 5m');
  });

  it('draws nothing where nobody is clocked in', () => {
    startedAt = null;
    expect(render(<ClockedInRow />)).toBe('');
  });
});
