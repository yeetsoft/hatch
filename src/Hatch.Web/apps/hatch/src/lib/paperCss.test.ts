/* The print view's stylesheet, read as text: there is no DOM in this runner to
   lay a page out in. What it looks like is the driver case's. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../paper.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations of every rule whose selector list names `selector` exactly. */
function rule(selector: string): string {
  return [...css.matchAll(/([^{}@;]+)\{([^{}]*)\}/g)]
    .filter(([, selectors]) => selectors.split(',').some((s) => s.trim() === selector))
    .map(([, , body]) => body.replace(/\s+/g, ' '))
    .join(' ');
}

describe('the paper', () => {
  it('is Letter with margins of three quarters of an inch', () => {
    expect(css).toMatch(/@page\s*\{\s*size:\s*Letter;\s*margin:\s*0\.75in;\s*\}/);
  });

  it('is a sheet seven inches wide with no shadow and no band, that can run on', () => {
    const sheet = rule('.hatch-paper.hatch-ambition-report-sheet');

    expect(sheet).toContain('width: 7in;');
    expect(sheet).toContain('box-shadow: none;');
    expect(sheet).toContain('background: var(--card);');
    expect(sheet).toContain('overflow: visible;');
    expect(rule('.hatch-paper.hatch-ambition-report-sheet::before')).toContain('content: none;');
    expect(css).not.toMatch(/gradient/);
  });

  it('sets body text at 12pt or more and captions at 9pt or more', () => {
    const steps = Object.fromEntries(
      [...rule('.hatch-paper').matchAll(/(--t-[\w]+):\s*([\d.]+)pt;/g)].map(([, name, size]) => [name, Number(size)]),
    );

    expect(Object.keys(steps).sort()).toEqual(
      ['--t-body', '--t-heading', '--t-label', '--t-meta', '--t-micro', '--t-section', '--t-subhead', '--t-title'],
    );
    expect(steps['--t-label']).toBe(9);
    expect(steps['--t-micro']).toBe(9);
    for (const name of ['--t-body', '--t-meta', '--t-section', '--t-subhead', '--t-heading', '--t-title']) {
      expect(steps[name]).toBeGreaterThanOrEqual(12);
    }
    expect(rule('.hatch-paper')).toContain('font-size: var(--t-body);');
  });

  it('writes no size under the smallest step and no rule under a pixel', () => {
    for (const [, size] of css.matchAll(/font-size:\s*([^;]+);/g)) expect(size).toMatch(/^var\(--t-[\w]+\)$/);
    for (const [, width] of css.matchAll(/border(?:-\w+)?:\s*([\d.]+)px/g)) expect(Number(width)).toBeGreaterThanOrEqual(1);
  });

  it('keeps the grounds the words rely on', () => {
    expect(rule('.hatch-paper *')).toContain('print-color-adjust: exact;');
  });

  it('starts the second page on a new sheet, cards two to a row and never cut', () => {
    expect(rule('.hatch-paper__page--next')).toContain('break-before: page;');
    expect(rule('.hatch-paper .hatch-ambition-cards')).toContain('repeat(2, minmax(0, 1fr))');
    expect(rule('.hatch-paper .hatch-ambition-card')).toContain('break-inside: avoid;');
  });

  it('tells the capability states apart by shape', () => {
    expect(rule('.hatch-paper .hatch-ambition-swatch.hatch-ambition-in-flight')).toContain('background: var(--card);');
    expect(rule('.hatch-paper .hatch-ambition-swatch.hatch-ambition-waiting')).toContain('double');
    expect(rule('.hatch-paper .hatch-ambition-swatch.hatch-ambition-not-started')).toContain('dashed');
    expect(rule('.hatch-paper .hatch-ambition-card__dot--waiting')).toContain('double');
  });
});
