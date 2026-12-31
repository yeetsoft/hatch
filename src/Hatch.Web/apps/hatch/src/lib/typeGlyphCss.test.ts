/* The card's type tile gets its colour from the --type-* tokens in tokens.css
   alone - a hex literal here is a bug, per the brief on HA-547, and a --series-*
   token is not a type's to borrow. Read as text, the way
   claimCss.test.ts reads App.css - there is no DOM in this runner to lay
   anything out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { luminance } from '@hatch/ui';
import { parseTokenBlocks } from '@hatch/ui/palette';
import { describe, expect, it } from 'vitest';

const tokens = parseTokenBlocks(
  readFileSync(new URL('../../../../packages/ui/src/tokens.css', import.meta.url), 'utf8'),
);
const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations of every rule whose selector list names `selector` on its
    own - `.a` but not `.a-b`, and not `.a .b` - merged, later winning. */
function declarationsOf(selector: string): Record<string, string> {
  const props: Record<string, string> = {};
  for (const [, selectors, body] of css.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    if (!selectors.split(',').some((s) => s.trim() === selector)) continue;
    for (const statement of body.split(';')) {
      const colon = statement.indexOf(':');
      if (colon === -1) continue;
      props[statement.slice(0, colon).trim()] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
    }
  }
  return props;
}

describe('the board card type tile', () => {
  it('declares the nine type tokens on :root and in both dark blocks, and none for the ambition', () => {
    expect(tokens.light).not.toHaveProperty('--type-ambition');
    expect(tokens.dark).not.toHaveProperty('--type-ambition');
    expect(tokens.darkMedia).not.toHaveProperty('--type-ambition');
    for (const type of ['epic', 'story', 'task', 'bug', 'reflection', 'brainstorm', 'screening', 'shaping', 'work']) {
      const token = `--type-${type}`;
      expect(tokens.light, token).toHaveProperty(token);
      expect(tokens.dark, token).toHaveProperty(token);
      expect(tokens.darkMedia, token).toHaveProperty(token);
    }
  });

  it('keeps story on the primary and bug on the danger, in all three places', () => {
    for (const block of [tokens.light, tokens.dark, tokens.darkMedia]) {
      expect(block['--type-story']).toBe('var(--primary)');
      expect(block['--type-bug']).toBe('var(--danger)');
    }
  });

  it('authors the other seven as colours that differ between the themes', () => {
    for (const token of ['--type-epic', '--type-task', '--type-reflection', '--type-brainstorm', '--type-screening', '--type-shaping', '--type-work']) {
      expect(tokens.light[token]).toMatch(/^#[0-9a-f]{6}$/);
      expect(tokens.dark[token]).toMatch(/^#[0-9a-f]{6}$/);
      expect(tokens.dark[token]).not.toBe(tokens.light[token]);
    }
  });

  it('keeps the screening and shaping tiles at 3:1 or better against its picture, in both themes', () => {
    const ratio = (a: string, b: string) => {
      const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
      return (hi + 0.05) / (lo + 0.05);
    };
    for (const block of [tokens.light, tokens.dark, tokens.darkMedia]) {
      expect(ratio(block['--type-screening'], block['--on-accent'])).toBeGreaterThanOrEqual(3);
      expect(ratio(block['--type-shaping'], block['--on-accent'])).toBeGreaterThanOrEqual(3);
    }
  });

  it('keeps the work tile at 5:1 or better against its picture, in both themes, and a green no other type wears', () => {
    const ratio = (a: string, b: string) => {
      const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
      return (hi + 0.05) / (lo + 0.05);
    };
    for (const block of [tokens.light, tokens.dark, tokens.darkMedia]) {
      expect(ratio(block['--type-work'], block['--on-accent'])).toBeGreaterThanOrEqual(5);
    }
    for (const other of ['--type-screening', '--type-task', '--type-epic', '--type-brainstorm', '--type-reflection', '--type-shaping']) {
      expect(tokens.light[other]).not.toBe(tokens.light['--type-work']);
      expect(tokens.dark[other]).not.toBe(tokens.dark['--type-work']);
    }
  });

  it('has no per-type glyph colour rule in App.css', () => {
    expect(css).not.toMatch(/\.hatch-type-glyph--/);
    expect(css).not.toMatch(/\.hatch-type-glyph-shape/);
  });

  it('paints the picture in the accent ink', () => {
    expect(declarationsOf('.hatch-type-tile-picture')['fill']).toBe('var(--on-accent)');
    expect(declarationsOf('.hatch-type-tile-stroke')['stroke']).toBe('var(--on-accent)');
  });
});
