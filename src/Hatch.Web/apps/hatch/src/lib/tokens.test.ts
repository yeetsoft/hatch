/* This lives in apps/hatch because packages/ui has no test runner and
   `make test-web` only loops over the apps. tokens.css's dark palette is
   authored twice on purpose - once under prefers-color-scheme, once under
   [data-theme='dark'] - so the manual override wins regardless of the OS. This
   is the thing that would otherwise only be caught by eye: the two blocks
   drifting apart, or a token declared in the dark blocks with no light answer
   at all. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { parseTokenBlocks } from '@hatch/ui/palette';
import { describe, expect, it } from 'vitest';
import { channels, luminance } from '@hatch/ui';

const { light, dark: darkAttr, darkMedia } = parseTokenBlocks(
  readFileSync(new URL('../../../../packages/ui/src/tokens.css', import.meta.url), 'utf8'),
);

describe('tokens.css', () => {
  it('keeps the two dark blocks identical', () => {
    expect(darkAttr).toEqual(darkMedia);
  });

  it('declares every dark token on the light :root too', () => {
    for (const prop of Object.keys(darkAttr)) {
      if (!prop.startsWith('--')) continue;
      expect(light, `${prop} is declared in the dark blocks but not on :root`).toHaveProperty(prop);
    }
  });

  /* The fills painted as the bar is repeat its hexes rather than reading them,
     so that a holiday look, which moves --chrome, cannot move them. */
  it('declares --fill-from and --fill-to as the hexes of --chrome and --chrome-end in every block', () => {
    for (const block of [light, darkAttr, darkMedia]) {
      expect(block['--fill-from']).toBe(block['--chrome']);
      expect(block['--fill-to']).toBe(block['--chrome-end']);
      expect(block['--fill-from']).toMatch(/^#/);
      expect(block['--fill-to']).toMatch(/^#/);
    }
  });

  it('keeps holiday.css from declaring a --fill- token', () => {
    const holiday = readFileSync(new URL('../../../../packages/ui/src/theme/holiday/holiday.css', import.meta.url), 'utf8');
    expect(holiday.replace(/\/\*[\s\S]*?\*\//g, '')).not.toMatch(/--fill-/);
  });

  /* A type step is not themed: the public site's headline size is on :root
     alone, and sits between the display step and a page-sized heading. */
  it('declares --t-hero on :root only, between 40px and 48px', () => {
    expect(darkAttr).not.toHaveProperty('--t-hero');
    expect(darkMedia).not.toHaveProperty('--t-hero');
    expect(light).toHaveProperty('--t-hero');
    const size = Number.parseFloat(light['--t-hero']);
    expect(light['--t-hero']).toMatch(/px$/);
    expect(size).toBeGreaterThanOrEqual(40);
    expect(size).toBeLessThanOrEqual(48);
  });

  /* Fixed tokens: the console is dark in both themes. Somebody tidying the
     dark blocks "for completeness" would turn it white in one of them. */
  it('declares the console tokens on :root and in neither dark block', () => {
    const tokens = ['--console', '--console-line', '--on-console', '--console-dim', '--console-glow'];
    for (const prop of tokens) {
      expect(light, `${prop} is missing from :root`).toHaveProperty(prop);
      expect(darkAttr, `${prop} must not be redefined in [data-theme='dark']`).not.toHaveProperty(prop);
      expect(darkMedia, `${prop} must not be redefined under prefers-color-scheme`).not.toHaveProperty(prop);
    }
  });

  /* Themed tokens: the dark half is authored, not inherited. A token left on
     :root alone would draw the light shade on a dark card, and a light shade
     pasted into the dark blocks would too - so the dark value must differ. */
  it('declares the flow-viz tokens on :root and in both dark blocks, authored per theme', () => {
    const tokens = ['turn', 'family', 'person', 'other'].flatMap((kind) => [`--flow-${kind}`, `--on-flow-${kind}`]);
    for (const prop of tokens) {
      expect(light, `${prop} is missing from :root`).toHaveProperty(prop);
      expect(darkAttr, `${prop} is missing from [data-theme='dark']`).toHaveProperty(prop);
      expect(darkMedia, `${prop} is missing under prefers-color-scheme`).toHaveProperty(prop);
    }
    for (const kind of ['turn', 'family', 'person', 'other']) {
      const fill = `--flow-${kind}`;
      for (const [name, block] of [['light', light], ['dark', darkAttr]] as const) {
        expect(block[fill], `${fill} on ${name} must be an opaque 6-digit hex`).toMatch(/^#[0-9a-f]{6}$/i);
      }
      expect(darkAttr[fill], `${fill} in the dark blocks is the light shade`).not.toBe(light[fill]);
    }
  });

  it('carries the chrome tokens in both dark blocks', () => {
    expect(darkAttr).toHaveProperty('--chrome');
    expect(darkMedia).toHaveProperty('--chrome');
  });

  /* The number inside a lane's green dot, and the pale bar behind it. The ink is
     the accent ink, which differs by theme: white on the dark theme's green is
     unreadable. */
  it('declares the lane tokens in every block, the number in the dot clearing 4.5:1 on the green', () => {
    for (const block of [light, darkAttr, darkMedia]) {
      expect(block).toHaveProperty('--lane-run');
      expect(block).toHaveProperty('--lane-likely');
      expect(block['--capability-holds']).toBe('var(--success-fill)');
      expect(block['--on-capability-holds']).toBe('var(--on-accent)');
    }
    for (const block of [light, darkAttr]) {
      const [high, low] = [block['--on-accent'], block['--success-fill']]
        .map((hex) => luminance(hex))
        .sort((a, b) => b - a);

      expect((high + 0.05) / (low + 0.05)).toBeGreaterThanOrEqual(4.5);
    }
  });

  /* The budget battery and the usage bars - authored per theme like the
     flow-viz tokens, so dark can lift the red without the light figures
     moving. Each pairing must itself clear 4.5:1, in both themes. */
  it('declares the ramp tokens on :root and in both dark blocks, each pairing clearing 4.5:1', () => {
    const tones = ['low', 'mid', 'high'];
    for (const tone of tones) {
      const fill = `--ramp-${tone}`;
      const ink = `--on-ramp-${tone}`;
      for (const [name, block] of [['light', light], ['dark', darkAttr]] as const) {
        expect(block, `${fill} is missing from ${name}`).toHaveProperty(fill);
        expect(block, `${ink} is missing from ${name}`).toHaveProperty(ink);

        const fillLuminance = luminance(block[fill]);
        const inkLuminance = block[ink] === '#ffffff' ? 1 : 0;
        const [hi, lo] = inkLuminance >= fillLuminance ? [inkLuminance, fillLuminance] : [fillLuminance, inkLuminance];
        const ratio = (hi + 0.05) / (lo + 0.05);

        expect(ratio, `${ink} on ${fill} in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(4.5);
      }
    }
  });

  /* Fixed like --console*: the series are a fixed order, so is their label. */
  it('declares --on-series on :root and in neither dark block', () => {
    expect(light).toHaveProperty('--on-series');
    expect(darkAttr).not.toHaveProperty('--on-series');
    expect(darkMedia).not.toHaveProperty('--on-series');
  });

  /* The flame's two colours: amber in both themes, so red stays the bug's. */
  it('declares --heat and --heat-core on :root and in neither dark block', () => {
    for (const token of ['--heat', '--heat-core']) {
      expect(light).toHaveProperty(token);
      expect(darkAttr).not.toHaveProperty(token);
      expect(darkMedia).not.toHaveProperty(token);
    }
  });

  /* The ground a tile is drawn against on a card owed an answer: --warn-bg is
     translucent, so the wash is composited over --bg, and the dark blocks carry
     the alpha --warn-bg carries there. */
  it('declares --warn-ground on :root and in both dark blocks, as the wash over --bg', () => {
    expect(light['--warn-ground']).toBe('color-mix(in srgb, var(--warn) 8%, var(--bg))');
    expect(darkAttr['--warn-ground']).toBe('color-mix(in srgb, var(--warn) 14%, var(--bg))');
    expect(darkMedia['--warn-ground']).toBe('color-mix(in srgb, var(--warn) 14%, var(--bg))');
  });

  /* The scope control's expedite arrow (HA-2358): the glyph sits directly on
     the panel's card ground, so this is the pairing that has to read, not
     --level-up against --bg. */
  it('declares --level-up on :root and in both dark blocks, clearing 3:1 against --card', () => {
    for (const [name, block] of [['light', light], ['dark', darkAttr]] as const) {
      expect(block, `--level-up is missing from ${name}`).toHaveProperty('--level-up');
      expect(block, `--card is missing from ${name}`).toHaveProperty('--card');

      const fillLuminance = luminance(block['--level-up']);
      const cardLuminance = luminance(block['--card']);
      const [hi, lo] = fillLuminance >= cardLuminance ? [fillLuminance, cardLuminance] : [cardLuminance, fillLuminance];
      const ratio = (hi + 0.05) / (lo + 0.05);

      expect(ratio, `--level-up on --card in ${name} is below 3:1`).toBeGreaterThanOrEqual(3);
    }
  });

  /* A ground that is a color-mix of a channel over --bg, mixed here the way the browser
     does it. The name is the channel token, so a ground that mixes another fails. */
  const mixed = (token: string, ground: string, channel: string, bg: string): string => {
    const match = new RegExp(`^color-mix\\(in srgb, var\\(${token}\\) (\\d+)%, var\\(--bg\\)\\)$`).exec(ground);
    expect(match, `the ground is not a mix of ${token} over --bg: ${ground}`).not.toBeNull();
    const share = Number(match![1]) / 100;
    const [a, b] = [channels(channel), channels(bg)];
    return (
      '#' + a.map((c, i) => Math.round(c * share + b[i] * (1 - share)).toString(16).padStart(2, '0')).join('')
    );
  };

  /* The chip on a card that has sat too long (lib/cardAge.ts): its ink reads on the
     tint, which is --aged-bg laid over the block's own --bg. The ground is a
     color-mix, so it is mixed here the way the browser does it. */
  it('declares the aged tokens on :root and in both dark blocks, ink clearing 4.5:1 on the ground', () => {
    for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
      for (const prop of ['--aged', '--aged-bg', '--aged-ground', '--aged-ink']) {
        expect(block, `${prop} is missing from ${name}`).toHaveProperty(prop);
      }
      const ground = mixed('--aged', block['--aged-ground'], block['--aged'], block['--bg']);
      const inkLuminance = luminance(block['--aged-ink']);
      const groundLuminance = luminance(ground);
      const [hi, lo] =
        inkLuminance >= groundLuminance ? [inkLuminance, groundLuminance] : [groundLuminance, inkLuminance];
      const ratio = (hi + 0.05) / (lo + 0.05);

      expect(ratio, `--aged-ink on --aged-ground in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(4.5);
    }
    // Authored per theme, not inherited.
    expect(darkAttr['--aged-ink']).not.toBe(light['--aged-ink']);
  });

  /* The wash on a human-work card: the muted text of the card reads on the ground,
     which is --person-bg laid over the block's own --bg. */
  it('declares the person tokens on :root and in both dark blocks, --muted clearing 4.5:1 on the ground', () => {
    for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
      for (const prop of ['--person-bg', '--person-ground']) {
        expect(block, `${prop} is missing from ${name}`).toHaveProperty(prop);
      }
      const ground = mixed('--flow-person', block['--person-ground'], block['--flow-person'], block['--bg']);
      const mutedLuminance = luminance(block['--muted']);
      const groundLuminance = luminance(ground);
      const [hi, lo] =
        mutedLuminance >= groundLuminance ? [mutedLuminance, groundLuminance] : [groundLuminance, mutedLuminance];
      const ratio = (hi + 0.05) / (lo + 0.05);

      expect(ratio, `--muted on --person-ground in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(4.5);
    }
  });

  /* The gradient ink paints text straight on the page, so each stop is held
     against that block's own --bg. */
  it('declares the gradient ink stops on :root and in both dark blocks, each clearing 4.5:1 on --bg', () => {
    for (const token of ['--gradient-ink-from', '--gradient-ink-to']) {
      for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
        expect(block, `${token} is missing from ${name}`).toHaveProperty(token);
        expect(block[token], `${token} in ${name} is not an opaque 6-digit hex`).toMatch(/^#[0-9a-f]{6}$/i);
        expect(block, `--bg is missing from ${name}`).toHaveProperty('--bg');

        const inkLuminance = luminance(block[token]);
        const bgLuminance = luminance(block['--bg']);
        const [hi, lo] = inkLuminance >= bgLuminance ? [inkLuminance, bgLuminance] : [bgLuminance, inkLuminance];
        const ratio = (hi + 0.05) / (lo + 0.05);

        expect(ratio, `${token} on --bg in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(4.5);
      }
    }
  });

  /* The readiness chart's four stages. A stage's word is written in its -ink on
     a card, and the four fills are one ramp: deeper as the level climbs in light,
     brighter in dark. */
  const TRL_STAGES = ['concept', 'prototype', 'beta', 'live'];
  const BLOCKS = [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const;

  it('declares each stage fill and ink on :root and in both dark blocks, authored per theme', () => {
    for (const token of TRL_STAGES.flatMap((stage) => [`--trl-${stage}`, `--trl-${stage}-ink`])) {
      for (const [name, block] of BLOCKS) {
        expect(block, `${token} is missing from ${name}`).toHaveProperty(token);
        expect(block[token], `${token} in ${name} is not an opaque 6-digit hex`).toMatch(/^#[0-9a-f]{6}$/i);
      }
      expect(darkAttr[token], `${token} is not authored for dark`).not.toBe(light[token]);
    }
  });

  it('keeps an empty stage cell the line colour in every theme', () => {
    for (const [name, block] of BLOCKS) {
      expect(block['--trl-empty'], `--trl-empty in ${name}`).toBe('var(--line)');
    }
  });

  it('keeps each stage ink at 4.5:1 or better on --card, in every theme', () => {
    for (const token of TRL_STAGES.map((stage) => `--trl-${stage}-ink`)) {
      for (const [name, block] of BLOCKS) {
        const inkLuminance = luminance(block[token]);
        const cardLuminance = luminance(block['--card']);
        const [hi, lo] = inkLuminance >= cardLuminance ? [inkLuminance, cardLuminance] : [cardLuminance, inkLuminance];
        const ratio = (hi + 0.05) / (lo + 0.05);

        expect(ratio, `${token} on --card in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(4.5);
      }
    }
  });

  /* The held mark sits on the bar: fixed amber, in every block, readable on --chrome. */
  it('declares --on-chrome-warn on :root and in both dark blocks, at 4.4:1 or better on --chrome', () => {
    for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
      expect(block, `--on-chrome-warn is missing from ${name}`).toHaveProperty('--on-chrome-warn');
      const [hi, lo] = [luminance(block['--on-chrome-warn']), luminance(block['--chrome'])].sort((a, b) => b - a);
      expect((hi + 0.05) / (lo + 0.05), `--on-chrome-warn on --chrome in ${name} is below 4.4:1`).toBeGreaterThanOrEqual(4.4);
    }
  });

  /* The egg on the bar: the same two stops in every theme, fixed, so declared on
     :root alone and inherited into dark. Each holds 3:1 on --chrome, and on
     --chrome-end too, since the gallery's bar specimen runs to it. */
  it('declares the egg stops on :root and in neither dark block, at 3:1 or better on the bar', () => {
    for (const prop of ['--hatch-mark-from', '--hatch-mark-to']) {
      expect(light, `${prop} is missing from :root`).toHaveProperty(prop);
      expect(darkAttr, `${prop} must not be redefined in [data-theme='dark']`).not.toHaveProperty(prop);
      expect(darkMedia, `${prop} must not be redefined under prefers-color-scheme`).not.toHaveProperty(prop);
      for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
        for (const ground of ['--chrome', '--chrome-end']) {
          const [hi, lo] = [luminance(light[prop]), luminance(block[ground])].sort((a, b) => b - a);
          expect((hi + 0.05) / (lo + 0.05), `${prop} on ${ground} in ${name} is below 3:1`).toBeGreaterThanOrEqual(3);
        }
      }
    }
  });

  /* The Assistant's mark on the bar: four flat colours, the same in every theme,
     fixed, so declared on :root alone. Each holds 3:1 on --chrome and on
     --chrome-end, and App.css fills its piece with it. */
  it('declares the Assistant mark colours on :root and in neither dark block, at 3:1 or better on the bar, and fills each piece', () => {
    const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');
    const pieces = {
      '--assistant-yolk': 'assistant-mark__yolk',
      '--assistant-shell-1': 'assistant-mark__shell--1',
      '--assistant-shell-2': 'assistant-mark__shell--2',
      '--assistant-shell-3': 'assistant-mark__shell--3',
    };
    for (const [prop, piece] of Object.entries(pieces)) {
      expect(light, `${prop} is missing from :root`).toHaveProperty(prop);
      expect(darkAttr, `${prop} must not be redefined in [data-theme='dark']`).not.toHaveProperty(prop);
      expect(darkMedia, `${prop} must not be redefined under prefers-color-scheme`).not.toHaveProperty(prop);
      for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
        for (const ground of ['--chrome', '--chrome-end']) {
          const [hi, lo] = [luminance(light[prop]), luminance(block[ground])].sort((a, b) => b - a);
          expect((hi + 0.05) / (lo + 0.05), `${prop} on ${ground} in ${name} is below 3:1`).toBeGreaterThanOrEqual(3);
        }
      }
      expect(css, `${prop} does not fill .${piece} in App.css`).toMatch(
        new RegExp(`\\.assistant-mark--bar \\.${piece}\\s*\\{\\s*fill:\\s*var\\(${prop}\\);`),
      );
    }
    expect(css, 'forced colours must give the pieces back to currentColor').toMatch(
      /@media \(forced-colors: active\) \{\s*\.assistant-mark--bar \.assistant-mark__yolk,[^{]*\{\s*fill:\s*currentColor;/,
    );
  });

  /* The Peck egg on the bar wears Peck's own colours. They are Peck's to change,
     so this reads peck.css itself and fails, naming the token, when they part.
     The egg is not held to 3:1 on the bar: Peck's orange is 2.46:1 on the light
     bar's #0052a3 and 4.11:1 on the dark #0f2f6b (dark's #ff6a33 is 4.49:1), and
     no orange in Peck's palette reaches 3:1 on the light bar (its lightest,
     #ff7a45, is 2.97:1). Peck's colour is kept and the ink tick carries the
     detail, so the tick is held to 4.5:1 on the egg. */
  it('holds the Peck egg tokens equal to peck.css, with a tick at 4.5:1 on the egg', () => {
    const peckCss = readFileSync(new URL('../../../peck/src/peck.css', import.meta.url), 'utf8').replace(
      /\/\*[\s\S]*?\*\//g,
      '',
    );
    const declarations = (block: string | undefined): Record<string, string> => {
      const found: Record<string, string> = {};
      for (const statement of (block ?? '').split(';')) {
        const colon = statement.indexOf(':');
        if (colon === -1) continue;
        const name = statement.slice(0, colon).trim();
        if (name.startsWith('--')) found[name] = statement.slice(colon + 1).trim();
      }
      return found;
    };
    const peckLight = declarations(/^:root\s*\{([^}]*)\}/m.exec(peckCss)?.[1]);
    const peckDark = declarations(
      /@media \(prefers-color-scheme: dark\)\s*\{\s*:root\s*\{([^}]*)\}/.exec(peckCss)?.[1],
    );

    for (const [name, block, peck] of [
      ['light', light, peckLight],
      ['dark', darkAttr, peckDark],
      ['dark (media)', darkMedia, peckDark],
    ] as const) {
      expect(block['--peck-mark'], `--peck-mark is not peck.css's --accent in ${name}`).toBe(peck['--accent']);
      expect(block['--on-peck-mark'], `--on-peck-mark is not peck.css's --on-accent in ${name}`).toBe(
        peck['--on-accent'],
      );
      const [hi, lo] = [luminance(block['--on-peck-mark']), luminance(block['--peck-mark'])].sort((a, b) => b - a);
      expect((hi + 0.05) / (lo + 0.05), `--on-peck-mark on --peck-mark in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(
        4.5,
      );
    }
  });

  /* The danger dot sits on the bar too, where --danger itself is 1.5:1 in light. */
  it('declares --on-chrome-danger on :root and in both dark blocks, at 3:1 or better on --chrome', () => {
    for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
      expect(block, `--on-chrome-danger is missing from ${name}`).toHaveProperty('--on-chrome-danger');
      const [hi, lo] = [luminance(block['--on-chrome-danger']), luminance(block['--chrome'])].sort((a, b) => b - a);
      expect((hi + 0.05) / (lo + 0.05), `--on-chrome-danger on --chrome in ${name} is below 3:1`).toBeGreaterThanOrEqual(3);
    }
  });

  it('runs the stage ramp pale to deep in light and dim to bright in dark', () => {
    const ramp = (block: Record<string, string>) => TRL_STAGES.map((stage) => luminance(block[`--trl-${stage}`]));

    expect(ramp(light)).toEqual([...ramp(light)].sort((a, b) => b - a));
    for (const block of [darkAttr, darkMedia]) {
      expect(ramp(block)).toEqual([...ramp(block)].sort((a, b) => a - b));
    }
  });

  /* The ambition's tile (AmbitionTile) lays --on-accent on the gradient, so
     here the pairing is the ink against each stop, not the stop against --bg. */
  it('keeps --on-accent at 4.5:1 or better on each gradient ink stop, in every theme', () => {
    for (const token of ['--gradient-ink-from', '--gradient-ink-to']) {
      for (const [name, block] of [['light', light], ['dark', darkAttr], ['dark (media)', darkMedia]] as const) {
        expect(block, `--on-accent is missing from ${name}`).toHaveProperty('--on-accent');
        expect(block, `${token} is missing from ${name}`).toHaveProperty(token);

        const inkLuminance = luminance(block['--on-accent']);
        const stopLuminance = luminance(block[token]);
        const [hi, lo] = inkLuminance >= stopLuminance ? [inkLuminance, stopLuminance] : [stopLuminance, inkLuminance];
        const ratio = (hi + 0.05) / (lo + 0.05);

        expect(ratio, `--on-accent on ${token} in ${name} is below 4.5:1`).toBeGreaterThanOrEqual(4.5);
      }
    }
  });

  /* Read as text, as designCss.test.ts reads App.css: there is no DOM here to
     force colours in. */
  it('paints .hatch-gradient-ink by clipping to the text, and gives forced colours a plain ink', () => {
    const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');
    expect(css).toMatch(/\.hatch-gradient-ink\s*\{[^}]*color:\s*var\(--gradient-ink-from\)/);
    expect(css).toMatch(/@supports[^{]*background-clip:\s*text[^{]*\{\s*\.hatch-gradient-ink\s*\{[^}]*background-clip:\s*text/);
    expect(css).toMatch(
      /@media\s*\(forced-colors:\s*active\)\s*\{\s*\.hatch-gradient-ink\s*\{[^}]*background-image:\s*none[^}]*-webkit-text-fill-color:\s*currentColor/,
    );
  });
});
