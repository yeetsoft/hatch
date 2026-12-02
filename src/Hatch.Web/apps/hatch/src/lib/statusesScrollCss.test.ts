/* Pins the cues that the Statuses table scrolls sideways inside its card
   (HA-2944): a bar that stays drawn, and a shaded edge for platforms whose bars
   hide until touched. Read as text, the way proseClampCss.test.ts reads App.css:
   there is no DOM in this runner to lay anything out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations of every rule whose selector list names `selector` on its
    own, merged, later winning. */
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

const scroller = '.hatch-statuses-card .hatch-table-scroll--scroll';

describe('the statuses table scroll cues', () => {
  it('keeps a scrollbar drawn under the table', () => {
    const rule = declarationsOf(scroller);
    expect(rule).toHaveProperty('scrollbar-gutter', 'stable');
    expect(rule).toHaveProperty('scrollbar-color');
    expect(declarationsOf(`${scroller}::-webkit-scrollbar`)).toHaveProperty('height');
    expect(declarationsOf(`${scroller}::-webkit-scrollbar-thumb`)).toHaveProperty('background');
  });

  it('shades the edge that has more to scroll to', () => {
    const background = declarationsOf(scroller).background ?? '';
    expect(background).toContain('local');
    expect(background).toContain('scroll');
    expect(background.match(/linear-gradient/g)).toHaveLength(4);
    expect(declarationsOf(scroller)).toHaveProperty('background-color');
  });
});
