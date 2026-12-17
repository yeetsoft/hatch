/* The rules that colour the time split's patterns, and the rule that keeps
   its stylesheet to tokens. Read as text, the way wipCss.test.ts reads App.css
   - there is no DOM in this runner to lay anything out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { REASONS } from './timeSplit';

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

describe('the time split patterns', () => {
  it.each(REASONS)('%s has a ground and an ink that set fill, and a seg that sets stroke', (reason) => {
    expect(declarationsOf(`.hatch-time-split-ground--${reason}`)).toHaveProperty('fill');
    expect(declarationsOf(`.hatch-time-split-ink--${reason}`)).toHaveProperty('fill');
    expect(declarationsOf(`.hatch-time-split-seg--${reason}`)).toHaveProperty('stroke');
  });

  it('sets no fill on the segment rect, which would beat its pattern', () => {
    expect(declarationsOf('.hatch-time-split-seg')).not.toHaveProperty('fill');
    for (const reason of REASONS) {
      expect(declarationsOf(`.hatch-time-split-seg--${reason}`)).not.toHaveProperty('fill');
    }
  });

  it('draws the agent solid, on its own colour', () => {
    expect(declarationsOf('.hatch-time-split-ground--agent').fill).toBe('var(--primary)');
  });
});

describe('the time split stylesheet', () => {
  it('holds no colour of its own in any .hatch-time-split- rule', () => {
    const offenders = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
      .filter(([, selectors]) => selectors.includes('.hatch-time-split-') || selectors.includes('.hatch-time-split '))
      .filter(([, , body]) => /#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(/.test(body))
      .map(([, selectors]) => selectors.trim());

    expect(offenders).toEqual([]);
  });
});
