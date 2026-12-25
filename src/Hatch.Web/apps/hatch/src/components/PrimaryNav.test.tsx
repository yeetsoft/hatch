import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AssistantPanelProvider } from './AssistantPanel';
import { PrimaryNav } from './PrimaryNav';
import { barShape } from '../lib/barFold';
import { BarFoldContext } from '../lib/useBarFold';
import type { BarFoldValue } from '../lib/useBarFold';

let home: string | undefined;
vi.mock('../lib/useMe', () => ({
  useMe: () => ({ me: { kind: 'person', name: 'a', role: 'user', home }, isAdmin: false }),
}));

let unseen = 0;
let held: string[] = [];
vi.mock('../lib/useUnseenReplies', () => ({ useUnseenReplies: () => unseen, useHeldRunners: () => held }));

let peckOn = false;
vi.mock('../lib/usePeck', () => ({ usePeck: () => peckOn }));

/* Whether the docked panel has room: the Assistant entry is the panel's button when it does. */
let widePanel = false;
vi.mock('../lib/viewport', () => ({ useWidePanel: () => widePanel }));

/* The step of the bar's fold the nav is drawn at (lib/barFold.ts): 0 is nothing folded. */
let step = 0;

function renderAt(path: string): string {
  const fold: BarFoldValue = {
    ...barShape(step),
    step,
    setStep: () => {},
    usageOpen: false,
    setUsageOpen: () => {},
    attentionOpen: false,
    setAttentionOpen: () => {},
  };
  return renderToStaticMarkup(
    <MemoryRouter initialEntries={[path]}>
      <BarFoldContext.Provider value={fold}>
        <AssistantPanelProvider>
          <PrimaryNav tone="accent" />
        </AssistantPanelProvider>
      </BarFoldContext.Provider>
    </MemoryRouter>,
  );
}

function searchLink(html: string): string {
  const match = html.match(/<a[^>]*href="\/search"[^>]*>.*?<\/a>/);
  if (!match) throw new Error('Search link not found');
  return match[0];
}

describe('PrimaryNav', () => {
  it('lights Track on /portfolio, with Ambitions and Portfolio its first rows and no word of their own in the bar', () => {
    const html = renderAt('/portfolio');
    expect(html).toMatch(/<button[^>]*hatch-menu__trigger--active[^>]*>[^<]*Track/);
    const at = (to: string) => html.indexOf(`href="${to}"`);
    expect(at('/ambitions')).toBeGreaterThan(at('/search'));
    expect(at('/portfolio')).toBeGreaterThan(at('/ambitions'));
    expect(at('/dreams')).toBeGreaterThan(at('/portfolio'));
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

  it('puts the Assistant before Search and before Track', () => {
    const off = renderAt('/ambitions');
    const assistant = off.indexOf('href="/assistant"');
    const search = off.indexOf('href="/search"');
    expect(assistant).toBeGreaterThan(-1);
    expect(search).toBeGreaterThan(assistant);
    expect(search).toBeLessThan(off.indexOf('>Track<'));
    expect(off.indexOf('>Manage<')).toBeGreaterThan(search);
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

  it('draws the mark alone, named and with a tooltip, when nothing is waiting', () => {
    const link = assistantLink(renderAt('/ambitions'));
    expect(link).toContain('aria-label="Assistant"');
    expect(link).toContain('title="Assistant"');
    expect(link).toContain('<svg');
    expect(link).not.toContain('>Assistant<');
    expect(link).not.toContain('hatch-assistant-mark');
  });

  it('paints the Assistant link in the bar colours, and the panel button too', () => {
    const link = assistantLink(renderAt('/ambitions'));
    expect(link).toContain('class="assistant-mark--bar"');
    expect(link.match(/assistant-mark__shell--\d/g)).toHaveLength(3);
    expect(link.match(/assistant-mark__yolk/g)).toHaveLength(1);
    widePanel = true;
    try {
      const html = renderAt('/ambitions');
      const button = html.match(/<button[^>]*hatch-assistant-entry[^>]*>.*?<\/button>/)![0];
      expect(button).toContain('class="assistant-mark--bar"');
      expect(button.match(/assistant-mark__yolk/g)).toHaveLength(1);
      expect(button).not.toContain('hatch-assistant-mark');
    } finally {
      widePanel = false;
    }
  });

  it('draws one Menu button after the Assistant, and no group triggers, where the menus fold', () => {
    step = 2;
    try {
      const html = renderAt('/plan');
      const assistant = html.indexOf('href="/assistant"');
      const menu = html.indexOf('aria-label="Menu"');
      expect(menu).toBeGreaterThan(assistant);
      expect(html).not.toMatch(/<button[^>]*>(Track|Agents|Manage)</);
      expect(html.match(/<button[^>]*aria-label="Menu"[^>]*>/)![0]).toContain('hatch-menu__trigger--active');
      expect(html).toContain('href="/plan"');
    } finally {
      step = 0;
    }
  });

  it('draws the Menu button alone once Search and the Assistant join its list', () => {
    step = 6;
    try {
      const html = renderAt('/plan');
      const before = html.slice(0, html.indexOf('aria-label="Menu"'));
      expect(html).toContain('aria-label="Menu"');
      expect(before).not.toContain('href="/search"');
      expect(before).not.toContain('href="/assistant"');
      // Both are still reached, as the head of the button's list.
      expect(html.indexOf('href="/assistant"')).toBeGreaterThan(html.indexOf('aria-label="Menu"'));
      expect(html.indexOf('href="/search"')).toBeGreaterThan(html.indexOf('aria-label="Menu"'));
    } finally {
      step = 0;
    }
  });

  it('draws no Menu button where the menus fit', () => {
    expect(renderAt('/plan')).not.toContain('aria-label="Menu"');
  });

  it('no longer shows Ballot', () => {
    const html = renderAt('/ballot');
    expect(html).not.toContain('>Ballot<');
  });
});
