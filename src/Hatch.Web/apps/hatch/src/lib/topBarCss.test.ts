/* The bar at phone width: HA-959's step down of its own padding and each
   side's gap by one token, read the way modalCss.test.ts reaches into
   @hatch/ui's own CSS from this app, and statusStepCss.test.ts splits
   inside/outside a shared @media query - there is no DOM in this runner to
   lay the bar out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(
  new URL('../../../../packages/ui/src/components/TopBar.css', import.meta.url),
  'utf8',
).replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations of `selector` as they read inside `@media (${mediaQuery})`
    blocks alone - copied from barCss.test.ts/statusStepCss.test.ts. The wrong
    tool for a selector with no rule inside such a block, but right here since
    both selectors below get one. */
function declarationsWithin(mediaQuery: string, selector: string): Record<string, string> {
  const props: Record<string, string> = {};
  const needle = `@media (${mediaQuery}) {`;
  for (let start = css.indexOf(needle); start !== -1; start = css.indexOf(needle, start + needle.length)) {
    const openBrace = css.indexOf('{', start);
    let depth = 0;
    let end = openBrace;
    for (; end < css.length; end++) {
      if (css[end] === '{') depth++;
      else if (css[end] === '}') {
        depth--;
        if (depth === 0) break;
      }
    }
    const block = css.slice(openBrace + 1, end);

    for (const [, selectors, body] of block.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
      if (!selectors.split(',').some((s) => s.trim() === selector)) continue;
      for (const statement of body.split(';')) {
        const colon = statement.indexOf(':');
        if (colon === -1) continue;
        props[statement.slice(0, colon).trim()] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
      }
    }
  }
  if (Object.keys(props).length === 0) throw new Error(`no @media (${mediaQuery}) block in TopBar.css names ${selector}`);
  return props;
}

/** The declarations of every rule naming `selector`, with every `@media { }`
    block's text removed first - same depth-counting walk as
    declarationsWithin, discarding the block instead of reading it. Needed
    because both selectors here carry a rule outside the query as well as one
    inside it, so a flat last-rule-wins merge over the raw file would report
    the 40rem value as if it were unconditional - copied from
    statusStepCss.test.ts's declarationsOutsideMedia. */
function declarationsOutsideMedia(selector: string): Record<string, string> {
  let plain = '';
  let i = 0;
  while (i < css.length) {
    const at = css.indexOf('@media', i);
    if (at === -1) {
      plain += css.slice(i);
      break;
    }
    plain += css.slice(i, at);
    const openBrace = css.indexOf('{', at);
    let depth = 0;
    let end = openBrace;
    for (; end < css.length; end++) {
      if (css[end] === '{') depth++;
      else if (css[end] === '}') {
        depth--;
        if (depth === 0) break;
      }
    }
    i = end + 1;
  }

  const props: Record<string, string> = {};
  for (const [, selectors, body] of plain.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    if (!selectors.split(',').some((s) => s.trim() === selector)) continue;
    for (const statement of body.split(';')) {
      const colon = statement.indexOf(':');
      if (colon === -1) continue;
      props[statement.slice(0, colon).trim()] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
    }
  }
  return props;
}

describe('the bar at phone width', () => {
  it('steps the inner padding down one token', () => {
    expect(declarationsWithin('max-width: 40rem', '.hatch-topbar__inner')['padding-inline']).toBe('var(--sp-4)');
  });

  it('holds each side\'s gap at the 8px step (App.css narrows it further for a phone)', () => {
    expect(declarationsWithin('max-width: 40rem', '.hatch-topbar__side')['gap']).toBe('var(--sp-2)');
  });
});

describe('the bar outside phone width', () => {
  it('keeps the inner padding at its current token', () => {
    expect(declarationsOutsideMedia('.hatch-topbar__inner')['padding-inline']).toBe('var(--sp-5)');
  });

  it('keeps each side\'s gap at the one 8px step the marks are spaced by', () => {
    expect(declarationsOutsideMedia('.hatch-topbar__side')['gap']).toBe('var(--sp-2)');
  });
});

describe('a holiday look\'s ornament', () => {
  it('takes back the gap its room adds, at every width', () => {
    const gap = declarationsOutsideMedia('.hatch-topbar__inner')['gap'];
    expect(declarationsOutsideMedia('.hatch-topbar__room')['margin-inline-start']).toBe(`calc(-1 * ${gap})`);
    expect(css.match(/\.hatch-topbar__inner[^{]*\{[^}]*\bgap:[^;]+;/g)?.every((rule) => rule.includes(`gap: ${gap};`))).toBe(true);
  });

  it('draws neither box under forced colours, or in print', () => {
    for (const selector of ['.hatch-topbar__ornament', '.hatch-topbar__room']) {
      expect(css).toMatch(/@media \(forced-colors: active\), print \{/);
      const block = css.slice(css.indexOf('@media (forced-colors: active), print {'));
      expect(block.slice(0, block.indexOf('}'))).toContain(selector);
    }
  });
});
