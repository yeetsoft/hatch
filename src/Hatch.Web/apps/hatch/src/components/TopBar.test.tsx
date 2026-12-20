/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ThemeProvider, TopBar } from '@hatch/ui';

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

  it('marks the gear and says a reply is waiting only when asked to', () => {
    const render = (menuMark?: 'unread' | 'held') =>
      renderToStaticMarkup(
        <ThemeProvider>
          <TopBar appName="Test" menuMark={menuMark} />
        </ThemeProvider>,
      );

    const marked = render('unread');
    expect(marked).toMatch(/<button[^>]*aria-label="Settings and theme, a reply is waiting"/);
    expect(marked).toContain('<i class="hatch-assistant-mark" aria-hidden="true"></i>');
    expect(render()).not.toContain('hatch-assistant-mark');
  });

  it('marks the gear amber and says a runner is held, ahead of a reply waiting', () => {
    const render = (menuMark?: 'unread' | 'held') =>
      renderToStaticMarkup(
        <ThemeProvider>
          <TopBar appName="Test" menuMark={menuMark} />
        </ThemeProvider>,
      );

    const marked = render('held');
    expect(marked).toMatch(/<button[^>]*aria-label="Settings and theme, a runner is held"/);
    expect(marked).toContain('<i class="hatch-assistant-mark hatch-assistant-mark--held" aria-hidden="true"></i>');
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
});
