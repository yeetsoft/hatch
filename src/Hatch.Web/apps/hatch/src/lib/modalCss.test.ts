/* HA-200's regression test. Modal.css's `--framed` modifier and this app's
   own `.hatch-card` are two stylesheets' rules for the same element, and a
   plain last-rule-wins reader (declarationsOf, used by claimCss.test.ts and
   wipCss.test.ts) gets the wrong one once two selectors tie on specificity -
   which is exactly what was happening here. This resolves by specificity and
   then by source order, the same two steps a browser's cascade takes, over
   both stylesheets concatenated in the order the built bundle puts them:
   @hatch/ui's first, this app's own last. There is no DOM in this runner to
   lay a panel out in, so the cascade is read as text instead. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const strip = (css: string) => css.replace(/\/\*[\s\S]*?\*\//g, '');

const modalCss = strip(
  readFileSync(new URL('../../../../packages/ui/src/components/Modal.css', import.meta.url), 'utf8'),
);
const appCss = strip(readFileSync(new URL('../App.css', import.meta.url), 'utf8'));
const css = `${modalCss}\n${appCss}`;

interface Rule {
  classes: string[];
  specificity: number;
  order: number;
  declarations: Record<string, string>;
}

const rules: Rule[] = [];
let order = 0;
for (const [, selectors, body] of css.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
  const declarations: Record<string, string> = {};
  for (const statement of body.split(';')) {
    const colon = statement.indexOf(':');
    if (colon === -1) continue;
    declarations[statement.slice(0, colon).trim()] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
  }
  for (const selector of selectors.split(',')) {
    const trimmed = selector.trim();
    // Only a compound of class names - `.a.b` - is a rule either competitor
    // writes for the panel; a descendant combinator, a pseudo-class or an
    // id never is, so it is skipped rather than mismatched.
    if (!/^(\.[-\w]+)+$/.test(trimmed)) continue;
    const classes = trimmed.slice(1).split('.');
    rules.push({ classes, specificity: classes.length, order: order++, declarations });
  }
}

/** The declaration an element wearing every one of `classes` ends up painted
    with for `property` - the highest-specificity match, ties broken by which
    rule comes later in the bundle. */
function paint(classes: string[], property: string): string | undefined {
  const worn = new Set(classes);
  const matching = rules.filter((r) => r.classes.every((c) => worn.has(c)) && property in r.declarations);
  if (matching.length === 0) return undefined;
  matching.sort((a, b) => a.specificity - b.specificity || a.order - b.order);
  return matching[matching.length - 1].declarations[property];
}

describe('a framed modal panel, wearing this app\'s own .hatch-card', () => {
  it('is a flex column - the framed modifier wins over the app\'s block card', () => {
    expect(paint(['hatch-card', 'hatch-modal__panel', 'hatch-modal__panel--framed'], 'display')).toBe('flex');
  });

  it('still clips to its own radius, not the card\'s overflow', () => {
    expect(paint(['hatch-card', 'hatch-modal__panel', 'hatch-modal__panel--framed'], 'overflow')).toBe('hidden');
  });
});

/** The text of every at-rule block that opens with `prelude`, braces matched. */
function atRuleBlocks(source: string, prelude: RegExp): string[] {
  const blocks: string[] = [];
  const opener = new RegExp(`${prelude.source}[^{]*\\{`, 'g');
  for (let match = opener.exec(source); match; match = opener.exec(source)) {
    let depth = 1;
    let end = match.index + match[0].length;
    for (; end < source.length && depth > 0; end++) {
      if (source[end] === '{') depth++;
      else if (source[end] === '}') depth--;
    }
    blocks.push(source.slice(match.index + match[0].length, end - 1));
  }
  return blocks;
}

describe('a panel in a row of dialogs', () => {
  const inRow = ['hatch-card', 'hatch-modal__panel', 'hatch-modal__panel--in-row'];

  it('shares the row equally, at least 24rem or the row, whichever is less', () => {
    expect(paint(inRow, 'flex')).toBe('1 1 0');
    expect(paint(inRow, 'min-width')).toBe('min(24rem, 100%)');
  });

  it('is not given the lone dialog\'s 100% width over its share', () => {
    expect(paint(inRow, 'width')).toBe('auto');
  });

  it('sits in a row that scrolls sideways and does not centre by justify-content', () => {
    expect(paint(['hatch-modal__row'], 'overflow-x')).toBe('auto');
    expect(paint(['hatch-modal__row'], 'justify-content')).toBeUndefined();
  });
});

describe('the New issue dialog\'s own width', () => {
  const containerRules = atRuleBlocks(appCss, /@container/).join('\n');
  const mediaRules = atRuleBlocks(appCss, /@media \(max-width: 40rem\)/).join('\n');

  it('is a container, so what stacks inside it asks the dialog and not the screen', () => {
    expect(paint(['hatch-newissue-form'], 'container-type')).toBe('inline-size');
  });

  it('stacks Priority over Pre-approval and the footer\'s presses by container', () => {
    expect(containerRules).toContain('.hatch-newissue-form .hatch-field-pair');
    expect(containerRules).toContain('.hatch-newissue-actions');
  });

  it('leaves no screen-width rule for either, but keeps the screen rule for other forms\' pairs', () => {
    expect(mediaRules).not.toContain('.hatch-newissue-actions');
    expect(mediaRules).not.toMatch(/(^|[\s,])\.hatch-field-pair\s*[,{]/);
    expect(mediaRules).toContain('.hatch-field-pair:not(.hatch-newissue-form .hatch-field-pair)');
  });
});
