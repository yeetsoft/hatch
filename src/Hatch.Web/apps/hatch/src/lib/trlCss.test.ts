/* The bar's measures and the dots' rings. Read as text, the way
   ambitionCardsCss.test.ts reads App.css - there is no DOM in this runner to lay
   them out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

const rules = [...read('../App.css').matchAll(/([^{}@;]+)\{([^{}]*)\}/g)].map(([, selectors, body]) => ({
  selectors: selectors.split(',').map((s) => s.trim()),
  body: body.replace(/\s+/g, ' '),
}));

const bodyOf = (selector: string): string =>
  rules
    .filter((rule) => rule.selectors.includes(selector))
    .map((rule) => rule.body)
    .join(' ');

describe('the bar', () => {
  it('is nine cells, 10px tall with a 3px gap', () => {
    expect(bodyOf('.hatch-trl-bar')).toContain('grid-template-columns: repeat(9, minmax(0, 1fr))');
    expect(bodyOf('.hatch-trl-bar')).toContain('gap: 3px');
    expect(bodyOf('.hatch-trl-bar__cell')).toContain('height: 10px');
    expect(bodyOf('.hatch-trl-bar__cell')).toContain('background: var(--trl-empty)');
  });

  it('is rounded at the two ends alone', () => {
    expect(bodyOf('.hatch-trl-bar__cell')).not.toContain('border-radius');
    expect(bodyOf('.hatch-trl-bar__cell:first-child')).toContain('border-radius: var(--r-in) 0 0 var(--r-in)');
    expect(bodyOf('.hatch-trl-bar__cell:last-child')).toContain('border-radius: 0 var(--r-in) var(--r-in) 0');
  });
});

describe('the dots', () => {
  it('draw a red ring for stopped holding and no other look', () => {
    for (const dot of ['.hatch-trl-dot', '.hatch-capability-dot']) {
      expect(bodyOf(`${dot}--stopped`)).toContain('border-color: var(--danger)');
      for (const look of ['holds', 'in-flight', 'waiting', 'not-started']) {
        expect(bodyOf(`${dot}--${look}`)).not.toContain('--danger');
      }
    }
  });

  it('are 9px when small, with a muted dashed ring for not started', () => {
    expect(bodyOf('.hatch-trl-dot')).toContain('width: 9px');
    expect(bodyOf('.hatch-trl-dot')).toContain('height: 9px');
    expect(bodyOf('.hatch-trl-dot--not-started')).toContain('border-style: dashed');
    expect(bodyOf('.hatch-trl-dot--not-started')).toContain('border-color: var(--muted)');
  });
});
