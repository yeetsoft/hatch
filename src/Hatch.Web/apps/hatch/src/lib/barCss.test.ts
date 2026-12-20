/* The phone-width bar: the battery beside an attention control that carries
   no min-width at phone width, both 44px on a coarse pointer, the attention
   control's two states still measuring the same, and the small forms of both -
   squares, set by a `compact` prop and not by anything in the phone query.
   Read as text, the way touchCss.test.ts, wipCss.test.ts and
   confirmationsCss.test.ts read App.css - there is no DOM in this runner to
   lay anything out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations of every rule whose selector list names `selector` on its
    own - `.a` but not `.a-b`, and not `.a .b` - merged, later winning. A flat
    merge over the whole file, with no awareness of `@media`: the wrong tool
    for a selector with more than one rule naming it (see declarationsWithin),
    but right for everything else here. */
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

/** The declarations of `selector` as they read inside `@media (${mediaQuery})`
    blocks alone - for a selector a later, same-specificity rule elsewhere in
    the file also names, where a flat declarationsOf merge would silently
    report whichever rule is textually last rather than the one a given block
    actually sets. Throws when nothing names the selector, a guard against a
    typo'd one, unless `required` is false - for asserting a selector is
    absent from the query. The file has more than one block with this same
    query, so every one of them is searched and merged, later winning -
    depth-counting braces to find each block's matching close; nothing in this
    file nests an `@media` inside another. */
function declarationsWithin(mediaQuery: string, selector: string, required = true): Record<string, string> {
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
  if (required && Object.keys(props).length === 0) throw new Error(`no @media (${mediaQuery}) block in App.css names ${selector}`);
  return props;
}

/** The declarations of every rule naming `selector`, with every `@media { }`
    block's text removed first (same depth-counting walk as declarationsWithin,
    discarding the block instead of reading it) - copied from
    statusStepCss.test.ts (and topBarCss.test.ts). Needed once the phone query
    sets `.hatch-attention-control` too:
    declarationsOf would merge the phone block's `min-width: auto` straight
    over the desk's `136px`, since both rules name the same selector and the
    phone block comes later in the file. */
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

describe('the attention control at phone width', () => {
  it('reset to min-width: auto inside the phone query', () => {
    expect(declarationsWithin('max-width: 40rem', '.hatch-attention-control')['min-width']).toBe('auto');
  });

  it('still set min-width: 136px outside it', () => {
    expect(declarationsOutsideMedia('.hatch-attention-control')['min-width']).toBe('136px');
  });

  it('still measures the same resting as asking - neither state sets its own width', () => {
    expect(declarationsOf('.hatch-attention-rest')).not.toHaveProperty('width');
    expect(declarationsOf('.hatch-attention-rest')).not.toHaveProperty('min-width');
    expect(declarationsOf('.hatch-attention-asking')).not.toHaveProperty('width');
    expect(declarationsOf('.hatch-attention-asking')).not.toHaveProperty('min-width');
  });
});

describe('the small forms of the battery and the attention control', () => {
  it('are squares as wide as the bar is tall: 2.25rem', () => {
    expect(declarationsOutsideMedia('.hatch-battery-compact').width).toBe('2.25rem');
    expect(declarationsOutsideMedia('.hatch-attention-control.hatch-attention-compact').width).toBe('2.25rem');
  });

  it('are 44px wide on a coarse pointer, as they are tall', () => {
    expect(declarationsWithin('pointer: coarse', '.hatch-battery.hatch-battery-compact').width).toBe('44px');
    expect(declarationsWithin('pointer: coarse', '.hatch-attention-control.hatch-attention-compact').width).toBe('44px');
  });

  it('are not drawn by the phone query: the prop decides, so the fold can switch each on alone', () => {
    expect(declarationsWithin('max-width: 40rem', '.hatch-attention-pills', false)).toEqual({});
    expect(declarationsWithin('max-width: 40rem', '.hatch-attention-compact', false)).toEqual({});
    expect(declarationsWithin('max-width: 40rem', '.hatch-battery-compact', false)).toEqual({});
    expect(declarationsWithin('max-width: 40rem', '.hatch-battery-percent', false)).toEqual({});
  });

  it('draw the pills outside any query, and have no total pill', () => {
    expect(declarationsOutsideMedia('.hatch-attention-pills').display).toBe('flex');
    expect(css).not.toContain('hatch-attention-pill-total');
  });
});

describe('the battery and the attention control on a coarse pointer', () => {
  it('are both at least 44px tall, at every viewport width', () => {
    expect(declarationsOf('.hatch-battery')['min-height']).toBe('44px');
    expect(declarationsOf('.hatch-attention-control')['min-height']).toBe('44px');
  });
});

describe('the battery and the attention control on a fine pointer', () => {
  it('stand as tall as New and the project control', () => {
    expect(declarationsOf('.hatch-battery').height).toBe('2.25rem');
    expect(declarationsOf('.hatch-attention-control').height).toBe('2.25rem');
  });
});

describe('the gear', () => {
  it('is 24px in the app bar and in the standalone bar', () => {
    const icon = readFileSync(new URL('../../../../packages/ui/src/components/GearIcon.tsx', import.meta.url), 'utf8');
    expect(icon).toContain('width={24}');
    expect(icon).toContain('height={24}');
    const standalone = readFileSync(new URL('../../../../packages/ui/src/standalone/topbar.ts', import.meta.url), 'utf8');
    const gear = standalone.slice(standalone.indexOf('function gearIcon()'));
    expect(gear).toContain("setAttribute('width', '24')");
    expect(gear).toContain("setAttribute('height', '24')");
  });
});
