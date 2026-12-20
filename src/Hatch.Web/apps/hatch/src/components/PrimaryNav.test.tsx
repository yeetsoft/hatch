import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AssistantPanelProvider } from './AssistantPanel';
import { PrimaryNav } from './PrimaryNav';

let home: string | undefined;
vi.mock('../lib/useMe', () => ({
  useMe: () => ({ me: { kind: 'person', name: 'a', role: 'user', home }, isAdmin: false }),
}));

let clockedInAt: number | null = null;
vi.mock('../lib/useClockedIn', () => ({ useClockedIn: () => clockedInAt }));

let unseen = 0;
let held: string[] = [];
vi.mock('../lib/useUnseenReplies', () => ({ useUnseenReplies: () => unseen, useHeldRunners: () => held }));

let peckOn = false;
vi.mock('../lib/usePeck', () => ({ usePeck: () => peckOn }));

function renderAt(path: string): string {
  return renderToStaticMarkup(
    <MemoryRouter initialEntries={[path]}>
      <AssistantPanelProvider>
        <PrimaryNav tone="accent" />
      </AssistantPanelProvider>
    </MemoryRouter>,
  );
}

function searchLink(html: string): string {
  const match = html.match(/<a[^>]*href="\/search"[^>]*>.*?<\/a>/);
  if (!match) throw new Error('Search link not found');
  return match[0];
}

describe('PrimaryNav', () => {
  it('lights Track on /readiness, with Ambitions and Readiness its first rows and no word of their own in the bar', () => {
    const html = renderAt('/readiness');
    expect(html).toMatch(/<button[^>]*hatch-menu__trigger--active[^>]*>[^<]*Track/);
    const at = (to: string) => html.indexOf(`href="${to}"`);
    expect(at('/ambitions')).toBeGreaterThan(at('/search'));
    expect(at('/readiness')).toBeGreaterThan(at('/ambitions'));
    expect(at('/dreams')).toBeGreaterThan(at('/readiness'));
    expect(html.indexOf('>Track<')).toBeLessThan(at('/ambitions'));
    expect(at('/ambitions')).toBeLessThan(html.indexOf('>Agents<'));
  });

  it('leaves Track dark on the home page and offers Board in its place, lit on the board', () => {
    home = 'ambitions';
    try {
      const onHome = renderAt('/ambitions');
      expect(onHome).not.toContain('hatch-menu__trigger--active');
      expect(onHome).not.toContain('href="/ambitions"');
      expect(onHome).toContain('href="/board"');
      expect(renderAt('/board')).toMatch(/<button[^>]*hatch-menu__trigger--active[^>]*>[^<]*Track/);
    } finally {
      home = undefined;
    }
  });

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

  it('draws the clocked-in mark as a plain anchor to the note form, right after the Peck link', () => {
    peckOn = true;
    clockedInAt = Date.now() - (2 * 60 + 5) * 60_000 - 10_000;
    try {
      const html = renderAt('/ambitions');
      const match = html.match(/<a[^>]*href="\/peck\/note"[^>]*>.*?<\/a>/);
      expect(match, 'no mark').not.toBeNull();
      expect(match![0]).toContain('>Clocked in 2h 5m<');
      expect(match![0]).toContain('title="Write a note on your work session"');
      expect(match![0]).not.toContain('target=');
      expect(match![0]).not.toContain('rel=');
      expect(match![0]).not.toContain('aria-live');
      expect(html.indexOf('href="/peck/"')).toBeGreaterThan(-1);
      expect(html.indexOf('href="/peck/note"')).toBeGreaterThan(html.indexOf('href="/peck/"'));
    } finally {
      peckOn = false;
      clockedInAt = null;
    }
  });

  it('draws no mark when nobody is clocked in', () => {
    peckOn = true;
    clockedInAt = null;
    try {
      expect(renderAt('/ambitions')).not.toContain('/peck/note');
    } finally {
      peckOn = false;
    }
  });

  const assistantLink = (html: string) => html.match(/<a[^>]*href="\/assistant"[^>]*>.*?<\/a>/)![0];

  it('puts Assistant last, after Manage, and after Peck and its clocked-in mark', () => {
    const off = renderAt('/ambitions');
    expect(off.indexOf('href="/assistant"')).toBeGreaterThan(off.indexOf('>Manage<'));
    expect(off.slice(off.indexOf('href="/assistant"'))).not.toContain('<button');

    peckOn = true;
    clockedInAt = Date.now() - 60_000;
    try {
      const html = renderAt('/ambitions');
      expect(html.indexOf('href="/assistant"')).toBeGreaterThan(html.indexOf('href="/peck/note"'));
    } finally {
      peckOn = false;
      clockedInAt = null;
    }
  });

  it('lights Assistant on /assistant and every address under it, and not elsewhere', () => {
    expect(assistantLink(renderAt('/assistant'))).toContain('hatch-menu__trigger--active');
    expect(assistantLink(renderAt('/assistant/abc'))).toContain('hatch-menu__trigger--active');
    expect(assistantLink(renderAt('/ambitions'))).not.toContain('hatch-menu__trigger--active');
  });

  it('marks Assistant and says a reply is waiting while one is', () => {
    unseen = 2;
    try {
      const link = assistantLink(renderAt('/ambitions'));
      expect(link).toContain('aria-label="Assistant, a reply is waiting"');
      expect(link).toContain('<i class="hatch-assistant-mark" aria-hidden="true"></i>');
    } finally {
      unseen = 0;
    }
  });

  it('marks Assistant amber and names the held runner while one is held', () => {
    held = ['Nimbus'];
    try {
      const link = assistantLink(renderAt('/ambitions'));
      expect(link).toContain('aria-label="Assistant, holding Nimbus"');
      expect(link).toContain('<i class="hatch-assistant-mark hatch-assistant-mark--held" aria-hidden="true"></i>');
    } finally {
      held = [];
    }
  });

  it('holding wins over waiting when both are true', () => {
    held = ['Nimbus'];
    unseen = 2;
    try {
      const link = assistantLink(renderAt('/ambitions'));
      expect(link).toContain('aria-label="Assistant, holding Nimbus"');
      expect(link).toContain('<i class="hatch-assistant-mark hatch-assistant-mark--held" aria-hidden="true"></i>');
    } finally {
      held = [];
      unseen = 0;
    }
  });

  it('draws the word alone when nothing is waiting', () => {
    const link = assistantLink(renderAt('/ambitions'));
    expect(link).toContain('>Assistant</a>');
    expect(link).not.toContain('aria-label');
    expect(link).not.toContain('hatch-assistant-mark');
  });

  it('no longer shows Ballot', () => {
    const html = renderAt('/ballot');
    expect(html).not.toContain('>Ballot<');
  });
});
