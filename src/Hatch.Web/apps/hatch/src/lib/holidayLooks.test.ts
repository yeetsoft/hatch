/* holiday.css against the design: for every look with a file in
   packages/ui/src/theme/holiday/looks, the bar's contrast in both themes and
   the two dark bar rules equal; for a look with a paper, the paper equal to
   what the engine derives, and for one without, no paper rule at all.
   Looks are found by directory, so a look added later needs no edit here. */
/// <reference types="node" />
import { readdirSync, readFileSync } from 'node:fs';
import { contrastRatio, derivePalette, hexToOklch, IDENTITY, parseTokenBlocks, type TokenBlock } from '@hatch/ui/palette';
import { LOOKS } from '@hatch/ui/holiday';
import { describe, expect, it } from 'vitest';

const ui = (path: string) => new URL(`../../../../packages/ui/src/${path}`, import.meta.url);
const blocks = parseTokenBlocks(readFileSync(ui('tokens.css'), 'utf8'));
const css = readFileSync(ui('theme/holiday/holiday.css'), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

const files = readdirSync(ui('theme/holiday/looks'))
  .filter((name) => name.endsWith('.ts') && name !== 'index.ts')
  .map((name) => name.replace(/\.ts$/, ''))
  .sort();

/** The declarations of the one rule whose selector reads exactly `selector`, whitespace collapsed. */
function rule(selector: string): TokenBlock {
  const squash = (text: string) => text.replace(/\s+/g, ' ').trim();
  const wanted = squash(selector);
  const pattern = /([^{}]+)\{([^{}]*)\}/g;
  const found: TokenBlock[] = [];
  for (const match of css.matchAll(pattern)) {
    // `[^{}]+` cannot cross an at-rule's brace, so a rule inside @media matches on its own selector.
    const own = squash(match[1]);
    if (own !== wanted) continue;
    const props: TokenBlock = {};
    for (const statement of match[2].split(';')) {
      const colon = statement.indexOf(':');
      if (colon > 0) props[statement.slice(0, colon).trim()] = squash(statement.slice(colon + 1));
    }
    found.push(props);
  }
  if (found.length !== 1) throw new Error(`holiday.css: ${found.length} rules for ${selector}`);
  return found[0];
}

const barRule = (id: string, theme: 'light' | 'dark', form: 'media' | 'attr' = 'attr') =>
  theme === 'light'
    ? rule(`:root[data-holiday='${id}']`)
    : form === 'media'
      ? rule(`:root[data-holiday='${id}']:not([data-theme='light'])`)
      : rule(`:root[data-theme='dark'][data-holiday='${id}']`);

const paperRule = (id: string, theme: 'light' | 'dark', form: 'media' | 'attr' = 'attr') =>
  theme === 'light'
    ? rule(`:root:where([data-holiday='${id}'])`)
    : form === 'media'
      ? rule(`:root:where([data-holiday='${id}']):not([data-theme='light'])`)
      : rule(`:root:where([data-holiday='${id}'])[data-theme='dark']`);

const PAPER_TOKENS = ['--bg', '--card', '--ink', '--muted', '--line', '--line-strong'];
const EGG_LOW = '#f1dcba';
const NEW_FILL = '#fff6dc';

describe('holiday.css', () => {
  it('has a look file for each look the store offers, and no other', () => {
    expect(files).toEqual(LOOKS.map((look) => look.id).sort());
    expect(files.length).toBeGreaterThan(0);
  });

  it('declares the fixed tokens on a plain :root', () => {
    const fixed = rule(':root');
    expect(fixed).toMatchObject({
      '--holiday-red': '#e23b3b',
      '--holiday-red-deep': '#b3262b',
      '--holiday-gold': '#ffd35a',
      '--holiday-white': '#ffffff',
      '--holiday-egg-from': '#fffaf0',
      '--holiday-egg-to': EGG_LOW,
      '--holiday-new': NEW_FILL,
      '--holiday-new-hover': '#ffffff',
      '--holiday-pink': '#e0408f',
      '--holiday-rose': '#ff8fb1',
      '--holiday-ice': '#7fd8ff',
      '--holiday-sun': '#fff3c4',
    });
  });

  describe.each(files)('%s', (id) => {
    const look = LOOKS.find((entry) => entry.id === id)!;

    it.each(['light', 'dark'] as const)("gives the Holidays page's swatch the %s bar's three tokens", (theme) => {
      const swatch = `.hatch-holiday-swatch[data-look='${id}']`;
      const bar = barRule(id, theme);
      expect(rule(theme === 'light' ? swatch : `:root[data-theme='dark'] ${swatch}`)).toEqual(bar);
      if (theme === 'dark') expect(rule(`:root:not([data-theme='light']) ${swatch}`)).toEqual(bar);
    });

    it('keeps the two dark bar rules equal', () => {
      expect(barRule(id, 'dark', 'media')).toEqual(barRule(id, 'dark', 'attr'));
    });

    const paper = look.paper;
    if (paper) {
      it('keeps the two dark paper rules equal', () => {
        expect(paperRule(id, 'dark', 'media')).toEqual(paperRule(id, 'dark', 'attr'));
      });

      it.each(['light', 'dark'] as const)('derives its %s paper from its tint and hue', (theme) => {
        const block = blocks[theme];
        const primaryHue = hexToOklch(block['--primary']).h;
        const derived = derivePalette({ ...IDENTITY, tint: paper.tint, tintHue: paper.hue - primaryHue }, block);
        const written = paperRule(id, theme);
        expect(Object.keys(written).sort()).toEqual([...PAPER_TOKENS].sort());
        for (const token of PAPER_TOKENS) expect(written[token], `${id} ${theme} ${token}`).toBe(derived[token]);
      });
    } else {
      it('has no paper rule', () => {
        expect(() => paperRule(id, 'light')).toThrow(': 0 rules');
        expect(() => paperRule(id, 'dark', 'media')).toThrow(': 0 rules');
        expect(() => paperRule(id, 'dark', 'attr')).toThrow(': 0 rules');
      });
    }

    describe.each(['light', 'dark'] as const)('the %s bar', (theme) => {
      const block = blocks[theme];
      const bar = barRule(id, theme);
      const ends = [bar['--chrome'], bar['--chrome-end']];
      // The assistant shells are authored on :root only, so both themes read them from light.
      const shells = ['--assistant-shell-1', '--assistant-shell-2', '--assistant-shell-3'].map((token) => blocks.light[token]);

      it('declares its three tokens', () => {
        expect(Object.keys(bar).sort()).toEqual(['--chrome', '--chrome-end', '--chrome-glow']);
      });

      it('reads --on-chrome at 4.5 on both ends', () => {
        for (const end of ends) expect(contrastRatio(block['--on-chrome'], end), end).toBeGreaterThanOrEqual(4.5);
      });

      it('reads --chrome-glow at 3 on both ends', () => {
        for (const end of ends) expect(contrastRatio(bar['--chrome-glow'], end), end).toBeGreaterThanOrEqual(3);
      });

      it('reads the fixed marks at 3 on both ends', () => {
        const marks = [block['--on-chrome-warn'], block['--on-chrome-danger'], ...shells];
        for (const mark of marks) for (const end of ends) expect(contrastRatio(mark, end), `${mark} on ${end}`).toBeGreaterThanOrEqual(3);
      });

      it('reads the egg fill at 3 on both ends', () => {
        for (const end of ends) expect(contrastRatio(EGG_LOW, end), end).toBeGreaterThanOrEqual(3);
      });

      it('reads --chrome on the new-fill at 4.5', () => {
        expect(contrastRatio(bar['--chrome'], NEW_FILL)).toBeGreaterThanOrEqual(4.5);
      });
    });
  });
});
