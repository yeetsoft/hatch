/* The open epics under a lane are violet, the epic type's colour, in both
   themes: the bar and the legend's mark read the token, which tokens.css gives
   a value for light and for dark. Read as text, the way ambitionRowsCss.test.ts
   reads App.css - there is no DOM in this runner to paint it in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');
const tokens = readFileSync(new URL('../../../../packages/ui/src/tokens.css', import.meta.url), 'utf8');

/** The declarations of every rule whose selector list holds `selector` as one
    entry, merged, later winning. */
function declarationsOf(selector: string): Record<string, string> {
  const props: Record<string, string> = {};

  for (const [, selectors, body] of css.matchAll(/([^{}@;]+)\{([^{}]*)\}/g)) {
    if (!selectors.split(',').some((s) => s.trim() === selector)) continue;

    for (const statement of body.split(';')) {
      const colon = statement.indexOf(':');
      if (colon === -1) continue;

      props[statement.slice(0, colon).trim()] = statement
        .slice(colon + 1)
        .trim()
        .replace(/\s+/g, ' ');
    }
  }

  return props;
}

describe('the open epics', () => {
  it('draw the bar in the epic colour', () => {
    expect(declarationsOf('.hatch-ambition-lane__epic-bar').background).toBe('var(--type-epic)');
  });

  it('draw the legend mark in the epic colour', () => {
    expect(declarationsOf('.hatch-ambition-lanes__mark--epic').background).toBe('var(--type-epic)');
  });

  it('draw the chip dot in the epic colour', () => {
    expect(declarationsOf('.hatch-ambition-lane__epic-dot').background).toBe('var(--type-epic)');
  });

  it('are thinner than the run, and flat at the left where cut', () => {
    expect(declarationsOf('.hatch-ambition-lane__epic-bar').height).toBe('var(--sp-2)');
    expect(declarationsOf('.hatch-ambition-lane__run').height).toBe('var(--sp-3)');

    const cut = declarationsOf('.hatch-ambition-lane__epic-bar--cut');
    expect(cut['border-top-left-radius']).toBe('0');
    expect(cut['border-bottom-left-radius']).toBe('0');
  });

  it('take the lane’s own three columns, so a bar lines up with the lane', () => {
    const lane = declarationsOf('.hatch-ambition-lanes__chart .hatch-ambition-lane');
    const row = declarationsOf('.hatch-ambition-lane__epic');

    expect(row['grid-template-columns']).toBe(lane['grid-template-columns']);
    expect(row['column-gap']).toBe(lane['column-gap']);
    expect(declarationsOf('.hatch-ambition-lane__epics')['grid-column']).toBe('1 / -1');
  });

  it('keep today’s line from running through the chip: the block has the sheet’s ground, above the line', () => {
    const stand = declarationsOf('.hatch-ambition-lane__epic-stand');

    expect(stand.background).toBe('var(--card)');
    expect(Number(stand['z-index'])).toBeGreaterThan(Number(declarationsOf('.hatch-ambition-lanes__today')['z-index']));
  });

  it('have a violet in the light theme and another in the dark one', () => {
    const values = [...tokens.matchAll(/--type-epic:\s*([^;]+);/g)].map((m) => m[1].trim());

    expect(values.length).toBeGreaterThanOrEqual(2);
    expect(new Set(values).size).toBeGreaterThanOrEqual(2);
  });
});
