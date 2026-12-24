/* The colours July 4, Halloween and Thanksgiving draw the egg in, each held to 3:1 on both ends of its own bar, in
   both themes. The egg is drawn against the bar at 28 pixels, so a colour that falls under that vanishes. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { contrastRatio } from '@hatch/ui/palette';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../../../../packages/ui/src/theme/holiday/holiday.css', import.meta.url), 'utf8').replace(
  /\/\*[\s\S]*?\*\//g,
  '',
);

/** The hex a custom property is given on a plain :root. */
const token = (name: string): string => {
  const found = css.match(new RegExp(`\\n  ${name}: (#[0-9a-f]{6});`));
  if (!found) throw new Error(`holiday.css: no ${name} on :root`);
  return found[1];
};

/** Both ends of the bar, as holiday.css writes them for a look in a theme. */
const ends = (id: string, theme: 'light' | 'dark'): string[] => {
  const selector =
    theme === 'light' ? `:root\\[data-holiday='${id}'\\]` : `:root\\[data-theme='dark'\\]\\[data-holiday='${id}'\\]`;
  const block = css.match(new RegExp(`${selector} \\{([^}]*)\\}`))![1];
  return [block.match(/--chrome: (#[0-9a-f]{6})/)![1], block.match(/--chrome-end: (#[0-9a-f]{6})/)![1]];
};

const DRAWN: Record<string, string[]> = {
  'independence-day': ['--holiday-flag-blue'],
  halloween: ['--holiday-pumpkin', '--holiday-pumpkin-deep', '--holiday-stem'],
  thanksgiving: ['--holiday-coral', '--holiday-amber', '--holiday-gold'],
};

describe.each(Object.entries(DRAWN))('%s', (id, tokens) => {
  describe.each(['light', 'dark'] as const)('the %s bar', (theme) => {
    it.each(tokens)('reads %s at 3 on both ends', (name) => {
      for (const end of ends(id, theme)) expect(contrastRatio(token(name), end), `${name} on ${end}`).toBeGreaterThanOrEqual(3);
    });
  });
});

it('declares the face, which sits on the shell and the pumpkin, not on the bar', () => {
  expect(token('--holiday-face')).toBe('#2a1206');
  for (const shell of ['--holiday-pumpkin', '--holiday-pumpkin-deep', '--holiday-egg-from', '--holiday-egg-to']) {
    expect(contrastRatio(token('--holiday-face'), token(shell)), shell).toBeGreaterThanOrEqual(3);
  }
});
