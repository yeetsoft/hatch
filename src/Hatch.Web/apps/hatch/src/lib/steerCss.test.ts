/* The Steer bar's presses are thumb-sized on a phone, and there is no DOM in this runner to draw them in - so the
   stylesheet is read as text, the way pitchCss.test.ts reads it. The browser look is the ticket's. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The body of every phone block, joined. */
const phone = [...css.matchAll(/@media \(max-width: 40rem\)\s*\{([\s\S]*?)\n\}/g)].map((m) => m[1]).join('\n');

/** The declarations of the first rule in `from` whose selector list is exactly `selector`. */
function rule(from: string, selector: string): string {
  const found = [...from.matchAll(/([^{};]+)\{([^{}]*)\}/g)].find(([, selectors]) => selectors.trim() === selector);
  return found?.[2].replace(/\s+/g, ' ') ?? '';
}

describe('the Steer bar’s stylesheet', () => {
  it('sizes every control from one height, 44px on a phone', () => {
    expect(rule(phone, '.hatch-steer-bar')).toContain('--facet-h: 44px');
    expect(rule(css, '.hatch-steer-bar__search')).toContain('height: var(--facet-h)');
    expect(rule(css, 'button.hatch-steer-bar__item')).toContain('min-height: var(--facet-h)');
  });

  it('wraps rather than scrolling sideways', () => {
    expect(rule(css, '.hatch-steer-bar')).toContain('flex-wrap: wrap');
    expect(rule(css, '.hatch-steer-bar__filters')).toContain('flex-wrap: wrap');
  });

  it('is left off the paper', () => {
    expect(css.slice(css.indexOf('@media print'))).toContain('.hatch-steer-bar,');
  });
});

describe('the proposal rows’ stylesheet', () => {
  it('gives a phone a 44px press on the title, the tick and the presses around them', () => {
    expect(rule(phone, '.hatch-steer-proposal__title')).toContain('min-height: 44px');
    expect(css).toMatch(/\.hatch-steer-row__tick\s*\{\s*min-width: 44px;\s*min-height: 44px;/);
    expect(css).toMatch(/\.hatch-steer-more__press,\s*\.hatch-steer-outcome \.hatch-btn,[^{}]*\{\s*min-height: 44px;/);
  });

  it('wraps rather than scrolling sideways', () => {
    expect(rule(css, '.hatch-steer-proposal__main')).toContain('flex-wrap: wrap');
    expect(rule(css, '.hatch-steer-proposal__title')).toContain('overflow-wrap: anywhere');
  });
});
