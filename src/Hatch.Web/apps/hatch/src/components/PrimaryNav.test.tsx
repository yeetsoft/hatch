import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AssistantPanelProvider } from './AssistantPanel';
import { PrimaryNav } from './PrimaryNav';

vi.mock('../lib/useMe', () => ({
  useMe: () => ({ me: { kind: 'person', name: 'a', role: 'user' }, isAdmin: false }),
}));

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

  it('draws no link to /peck/ even while Peck is on: PeckEntry draws its mark, ahead of the nav', () => {
    peckOn = true;
    try {
      const html = renderAt('/ambitions');
      expect(html).not.toContain('/peck/');
      expect(html).not.toContain('>Peck<');
    } finally {
      peckOn = false;
    }
  });

  const assistantLink = (html: string) => html.match(/<a[^>]*href="\/assistant"[^>]*>.*?<\/a>/)![0];

  it('puts Assistant last, after Manage', () => {
    const off = renderAt('/ambitions');
    expect(off.indexOf('href="/assistant"')).toBeGreaterThan(off.indexOf('>Manage<'));
    expect(off.slice(off.indexOf('href="/assistant"'))).not.toContain('<button');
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
