/* The report's cards: two to a row on a desk and one on a phone, dots that wrap
   and never scroll, and the capability bar's own colours. Read as text, the way
   ambitionRowsCss.test.ts reads App.css - there is no DOM in this runner to lay
   them out in; the e2e test measures the rendered page. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

const mediaBodies = [...css.matchAll(/@media \(max-width: 40rem\) \{((?:[^{}]*\{[^{}]*\})*)\s*\}/g)].map((m) => m[1]);
const withoutMedia = css.replace(/@media[^{]*\{(?:[^{}]*\{[^{}]*\})*\s*\}/g, '');

/** The declarations of every rule whose selector list holds `selector`, merged. */
function declarationsOf(selector: string, inMedia = false): Record<string, string> {
  const props: Record<string, string> = {};
  const source = inMedia ? mediaBodies.join('\n') : withoutMedia;
  for (const [, selectors, body] of source.matchAll(/([^{}@;]+)\{([^{}]*)\}/g)) {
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

describe('the cards', () => {
  it('stand two to a row on a desk, in tracks that cannot be pushed wider', () => {
    const grid = declarationsOf('.hatch-ambition-cards');

    expect(grid.display).toBe('grid');
    expect(grid['grid-template-columns']).toBe('repeat(2, minmax(0, 1fr))');
  });

  it('stand one to a row on a phone', () => {
    expect(declarationsOf('.hatch-ambition-cards', true)['grid-template-columns']).toBe('minmax(0, 1fr)');
    expect(declarationsOf('.hatch-ambition-card__facts', true)['grid-template-columns']).toBe('minmax(0, 1fr)');
  });

  it('let a long word break rather than widen the card', () => {
    expect(declarationsOf('.hatch-ambition-card')['min-width']).toBe('0');
    expect(declarationsOf('.hatch-ambition-card__title')['overflow-wrap']).toBe('anywhere');
  });
});

describe('the dots', () => {
  it('wrap, so nothing scrolls sideways', () => {
    const dots = declarationsOf('.hatch-ambition-card__dots');

    expect(dots.display).toBe('flex');
    expect(dots['flex-wrap']).toBe('wrap');
  });

  it('are round, numbered and sized from the ladder', () => {
    const dot = declarationsOf('.hatch-ambition-card__dot');

    expect(dot['border-radius']).toBe('var(--r-pill)');
    expect(dot.height).toBe('var(--sp-6)');
    expect(dot['font-variant-numeric']).toBe('tabular-nums');
  });

  it('take the capability bar’s colours', () => {
    expect(declarationsOf('.hatch-ambition-card__dot--holds').background).toBe('var(--capability-holds)');
    expect(declarationsOf('.hatch-ambition-card__dot--holds').color).toBe('var(--on-capability-holds)');
    expect(declarationsOf('.hatch-ambition-card__dot--in-flight')['border-color']).toBe('var(--capability-in-flight)');
    expect(declarationsOf('.hatch-ambition-card__dot--waiting')['border-color']).toBe('var(--capability-waiting)');
    expect(declarationsOf('.hatch-ambition-card__dot--not-started')['border-color']).toBe(
      'var(--capability-not-started)',
    );
  });

  it('tell not started from in progress by the ring’s line, not its colour alone', () => {
    expect(declarationsOf('.hatch-ambition-card__dot--not-started')['border-style']).toBe('dashed');
  });

  it('show focus', () => {
    expect(declarationsOf('.hatch-ambition-card__dot:focus-visible').outline).toBe('2px solid var(--primary)');
  });

  it('use no colour that is not a token', () => {
    const block = css.slice(css.indexOf('.hatch-ambition-cards {'), css.indexOf('.hatch-ambition-card__facts {'));

    expect(block).not.toMatch(/#[0-9a-f]{3,8}\b|rgba?\(|hsla?\(/i);
  });
});
