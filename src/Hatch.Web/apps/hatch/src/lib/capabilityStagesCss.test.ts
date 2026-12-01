/* The stage view's columns and cards: five to a desk and one under another on a
   phone, tracks a long word cannot push wider, and the capability bar's own
   colours. Read as text, the way ambitionCardsCss.test.ts reads App.css - there
   is no DOM in this runner to lay them out in; the e2e test measures the
   rendered page. */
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

describe('the stage columns', () => {
  it('stand five to a row on a desk, in tracks that cannot be pushed wider', () => {
    const grid = declarationsOf('.hatch-capability-stages');

    expect(grid.display).toBe('grid');
    expect(grid['grid-template-columns']).toBe('repeat(5, minmax(0, 1fr))');
  });

  it('stack on a phone', () => {
    expect(declarationsOf('.hatch-capability-stages', true)['grid-template-columns']).toBe('minmax(0, 1fr)');
  });

  it('let a long word break rather than widen the card', () => {
    const card = declarationsOf('.hatch-capability-card');

    expect(card['min-width']).toBe('0');
    expect(card['overflow-wrap']).toBe('anywhere');
  });

  it('show focus', () => {
    expect(declarationsOf('.hatch-capability-card:focus-visible').outline).toBe('2px solid var(--primary)');
  });

  it('turn a waiting card amber, in the capability bar’s colour', () => {
    const card = declarationsOf('.hatch-capability-card--waiting');

    expect(card['border-color']).toBe('var(--capability-waiting)');
    expect(card.background).toBe('var(--warn-ground)');
    expect(declarationsOf('.hatch-capability-card__waiting').color).toBe('var(--warn-ink)');
  });

  it('keep a dot its own size beside a long name', () => {
    expect(declarationsOf('.hatch-capability-dot').flex).toBe('none');
  });
});
