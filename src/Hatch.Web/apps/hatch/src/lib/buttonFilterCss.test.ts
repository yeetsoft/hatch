/* HA-4219: a button's `filter` changes at once. WebKit on Linux crashes the
   page when a filter eases to or from none, which `transition: all` does on
   every hover that brightens or dims a button. Read as text, the way
   cardCss.test.ts reads App.css: the crash needs a real compositor and a busy
   machine, so what this can hold is the declaration that prevents it. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const read = (path: string) =>
  readFileSync(new URL(path, import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The `transition` of the first rule whose selector list names `selector` on its own. */
function transitionOf(css: string, selector: string): string | undefined {
  for (const [, selectors, body] of css.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    if (!selectors.split(',').some((s) => s.trim() === selector)) continue;
    return body.match(/(?:^|;)\s*transition\s*:\s*([^;]+)/)?.[1].trim().replace(/\s+/g, ' ');
  }
  return undefined;
}

describe('a button eases everything but its filter', () => {
  it.each([
    ['button', '../../../../packages/ui/src/base.css'],
    ['.hatch-btn', '../../../../packages/ui/src/components/Button.css'],
  ])('%s', (selector, path) => {
    expect(transitionOf(read(path), selector)).toBe('all var(--transition), filter 0s');
  });

  it('the top bar New button, which names what it eases', () => {
    const transition = transitionOf(read('../App.css'), '.hatch-topbar .hatch-topbar-new');

    expect(transition).toContain('color var(--transition)');
    expect(transition).not.toContain('filter');
  });
});
