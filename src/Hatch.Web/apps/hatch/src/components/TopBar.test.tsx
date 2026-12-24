/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ThemeProvider, TopBar } from '@hatch/ui';
import { HolidayContext, lookIds, ornamentOf } from '@hatch/ui/holiday';

/* packages/ui has no test runner (see menuState.test.ts's own comment), so
   this - the first component-render test anywhere in the app - lives here.
   No jsdom, no @testing-library/react: react-dom/server's
   renderToStaticMarkup is already resolvable and runs under vitest's default
   node environment. MenuRoot's useSyncExternalStore server snapshot answers
   "closed", but the panel markup is always present (visibility: hidden via
   CSS, not unmounted), so a static render is enough to check structure. */
describe('TopBar', () => {
  it('puts the gear trigger and the Theme row ahead of the app menu content', () => {
    const html = renderToStaticMarkup(
      <ThemeProvider>
        <TopBar appName="Test" menu={<a href="/x">X marks the spot</a>} />
      </ThemeProvider>,
    );

    expect(html).toMatch(/<button[^>]*aria-label="Settings and theme"/);

    const themeIndex = html.indexOf('<fieldset');
    const menuIndex = html.indexOf('X marks the spot');
    expect(themeIndex).toBeGreaterThan(-1);
    expect(menuIndex).toBeGreaterThan(themeIndex);

    /* The Random switch is part of the Theme row, so it too comes first. */
    const randomIndex = html.indexOf('role="switch"');
    expect(randomIndex).toBeGreaterThan(themeIndex);
    expect(menuIndex).toBeGreaterThan(randomIndex);
  });

  it('passes a leading link through unchanged, as a plain anchor', () => {
    const html = renderToStaticMarkup(
      <ThemeProvider>
        <TopBar appName="Test" leading={<a href="/peck/">Peck</a>} />
      </ThemeProvider>,
    );

    expect(html).toContain('<a href="/peck/">Peck</a>');
  });

  it('badges the gear and adds the note to its name only when asked to', () => {
    const render = (menuBadge?: { tone: 'danger' | 'warn' | 'neutral'; note: string }) =>
      renderToStaticMarkup(
        <ThemeProvider>
          <TopBar appName="Test" menuBadge={menuBadge} />
        </ThemeProvider>,
      );

    const badged = render({ tone: 'warn', note: '2 questions to answer' });
    expect(badged).toMatch(/<button[^>]*aria-label="Settings and theme, 2 questions to answer"/);
    expect(badged).toContain('<i class="hatch-menu-badge hatch-menu-badge--warn" aria-hidden="true"></i>');
    expect(badged).toContain('hatch-menu-badge-host');

    const plain = render();
    expect(plain).toMatch(/<button[^>]*aria-label="Settings and theme"/);
    expect(plain).not.toContain('hatch-menu-badge');
  });

  it('carries each tone of the badge', () => {
    for (const tone of ['danger', 'warn', 'neutral'] as const) {
      const html = renderToStaticMarkup(
        <ThemeProvider>
          <TopBar appName="Test" menuBadge={{ tone, note: 'something waits' }} />
        </ThemeProvider>,
      );
      expect(html).toContain(`hatch-menu-badge hatch-menu-badge--${tone}`);
    }
  });

  it('draws the top rows first in the panel, ahead of the Theme row', () => {
    const html = renderToStaticMarkup(
      <ThemeProvider>
        <TopBar appName="Test" menuTop={<button type="button">Usage row</button>} menu={<a href="/x">X marks the spot</a>} />
      </ThemeProvider>,
    );

    const top = html.indexOf('Usage row');
    expect(top).toBeGreaterThan(-1);
    expect(top).toBeLessThan(html.indexOf('<fieldset'));
    expect(top).toBeLessThan(html.indexOf('X marks the spot'));
  });

  it('carries the full-width modifier only when asked for it', () => {
    const full = renderToStaticMarkup(
      <ThemeProvider>
        <TopBar appName="Test" width="full" />
      </ThemeProvider>,
    );
    const measure = renderToStaticMarkup(
      <ThemeProvider>
        <TopBar appName="Test" />
      </ThemeProvider>,
    );

    expect(full).toContain('hatch-topbar__inner--full');
    expect(measure).not.toContain('hatch-topbar__inner--full');
  });

  it('keeps the word inside the logo link, which is named for where it goes', () => {
    const html = renderToStaticMarkup(
      <ThemeProvider>
        <TopBar appName="Hatch" homeLabel="Board" />
      </ThemeProvider>,
    );

    expect(html).toMatch(/<a[^>]*aria-label="Board"[^>]*>.*<span class="hatch-topbar__name">Hatch<\/span>.*<\/a>/);
  });
});

/* The word is hidden at every width, so its rule carries no media query. There
   is no DOM here to measure it in, so the stylesheet is read as text. */
describe('the bar\'s stylesheet', () => {
  const css = readFileSync(new URL('../../../../packages/ui/src/components/TopBar.css', import.meta.url), 'utf8').replace(
    /\/\*[\s\S]*?\*\//g,
    '',
  );

  it('visually hides the name rather than removing it, at every width', () => {
    const rule = /(^|\})\s*\.hatch-topbar__name\s*\{([^}]*)\}/.exec(css);
    expect(rule, 'no .hatch-topbar__name rule').not.toBeNull();
    expect(rule![2]).toContain('clip-path');
    expect(rule![2]).not.toMatch(/display:\s*none/);
  });

  it('has no .hatch-topbar__name rule inside an @media block', () => {
    let depth = 0;
    let media = 0;
    const found: boolean[] = [];
    for (const token of css.matchAll(/@media[^{]*\{|[{}]|[^{}]+/g)) {
      const text = token[0];
      if (text.startsWith('@media')) {
        media = depth + 1;
        depth += 1;
      } else if (text === '{') depth += 1;
      else if (text === '}') {
        depth -= 1;
        if (depth < media) media = 0;
      } else if (text.includes('.hatch-topbar__name')) found.push(media > 0);
    }
    expect(found.length).toBeGreaterThan(0);
    expect(found).not.toContain(true);
  });

  /* A holiday look's ornament: two boxes for the eye alone, and still the two sides the fold meter measures. */
  const inLook = (holiday: string | null) =>
    renderToStaticMarkup(
      <ThemeProvider>
        <HolidayContext.Provider value={holiday}>
          <TopBar appName="Test" />
        </HolidayContext.Provider>
      </ThemeProvider>,
    );

  const sides = (html: string) => html.match(/class="hatch-topbar__side[ "]/g)?.length;

  it.each(lookIds().filter((id) => ornamentOf(id)))('dresses the bar for %s', (id) => {
    const html = inLook(id);

    expect(html).toContain('<div class="hatch-topbar__ornament" aria-hidden="true">');
    expect(html).toContain('<div class="hatch-topbar__room" aria-hidden="true"><svg class="hatch-topbar__picture"');
    expect(html.indexOf('hatch-topbar__ornament')).toBeLessThan(html.indexOf('hatch-topbar__inner'));
    expect(sides(html)).toBe(2);
  });

  it('draws neither box with no look, one nobody has a file for, or a quiet look', () => {
    for (const holiday of [null, 'no-such-look', ...lookIds().filter((id) => !ornamentOf(id))]) {
      const html = inLook(holiday);
      expect(html).not.toContain('hatch-topbar__ornament');
      expect(html).not.toContain('hatch-topbar__room');
      expect(sides(html)).toBe(2);
    }
  });
});
