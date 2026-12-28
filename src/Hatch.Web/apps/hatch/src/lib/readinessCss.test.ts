/* The Readiness chart's measures: one set of columns for the bands, heads and
   rows, nine same-gap cells, and the phone's rearrangement. Read as text, the
   way trlCss.test.ts reads App.css - there is no DOM in this runner to lay
   them out in. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');
const phoneAt = css.indexOf('@media screen and (max-width: 720px) {', css.indexOf('.hatch-readiness-chart'));
const printAt = css.indexOf('@media print {', css.indexOf('.hatch-readiness-chart'));

const rulesIn = (source: string) =>
  [...source.matchAll(/([^{}@;]+)\{([^{}]*)\}/g)].map(([, selectors, body]) => ({
    selectors: selectors.split(',').map((s) => s.trim()),
    body: body.replace(/\s+/g, ' '),
  }));

/** The block's own text, found by counting braces from its opening one. */
function blockAt(at: number): string {
  const open = css.indexOf('{', at);
  let depth = 0;
  for (let i = open; i < css.length; i++) {
    if (css[i] === '{') depth++;
    if (css[i] === '}' && --depth === 0) return css.slice(open + 1, i);
  }
  throw new Error('The block never closes.');
}

const outside = css.slice(0, phoneAt);
const phone = blockAt(phoneAt);
const print = blockAt(printAt);

const bodyOf = (source: string, selector: string): string =>
  rulesIn(source)
    .filter((rule) => rule.selectors.includes(selector))
    .map((rule) => rule.body)
    .join(' ');

describe('the chart on a desk', () => {
  it('lays the bands, the heads and every row\'s line in one set of columns', () => {
    const columns = bodyOf(outside, '.hatch-readiness-chart');
    expect(columns).toContain('--readiness-columns:');
    for (const part of ['.hatch-readiness-top', '.hatch-readiness-heads', '.hatch-readiness-row__line']) {
      expect(bodyOf(outside, part)).toContain('grid-template-columns: var(--readiness-columns)');
    }
  });

  it('keeps tracks for what moved and for more, 0 wide until a chart gives them a width', () => {
    expect(bodyOf(outside, '.hatch-readiness-chart')).toMatch(/var\(--readiness-since, 0\) var\(--readiness-more, 0\)/);
    expect(bodyOf(outside, '.hatch-readiness-chart--since')).toContain('--readiness-since: 6rem');
  });

  it('puts what moved in the fourth column, in the danger ink where an area fell and nowhere else', () => {
    expect(bodyOf(outside, '.hatch-readiness-row__since')).toContain('grid-column: 4');
    expect(bodyOf(outside, '.hatch-readiness-row__since--up')).toContain('color: var(--primary-ink)');
    expect(bodyOf(outside, '.hatch-readiness-row__since--down')).toContain('color: var(--danger-ink)');
    expect(bodyOf(outside, '.hatch-readiness-row__since--up')).not.toContain('--danger-ink');
  });

  it('draws the bands, the heads and the dots in nine columns with the bar\'s own 3px gap', () => {
    for (const part of ['.hatch-readiness-bands', '.hatch-readiness-heads__levels', '.hatch-readiness-dots']) {
      expect(bodyOf(outside, part)).toContain('grid-template-columns: repeat(9, minmax(0, 1fr))');
      expect(bodyOf(outside, part)).toContain('column-gap: 3px');
    }
  });

  it('spans each stage over its own levels', () => {
    expect(bodyOf(outside, '.hatch-readiness-bands__band--concept')).toContain('grid-column: 1 / span 3');
    expect(bodyOf(outside, '.hatch-readiness-bands__band--prototype')).toContain('grid-column: 4 / span 2');
    expect(bodyOf(outside, '.hatch-readiness-bands__band--beta')).toContain('grid-column: 6');
    expect(bodyOf(outside, '.hatch-readiness-bands__band--live')).toContain('grid-column: 7 / span 3');
  });

  it('shows a dot\'s tooltip on a hover and on a keyboard focus, and not otherwise', () => {
    expect(bodyOf(outside, '.hatch-readiness-dot::after')).toContain('opacity: 0');
    expect(bodyOf(outside, '.hatch-readiness-dot:hover::after')).toContain('opacity: 1');
    expect(bodyOf(outside, '.hatch-readiness-dot:focus-visible::after')).toContain('opacity: 1');
    expect(bodyOf(outside, '.hatch-readiness-dot:focus-visible')).toContain('outline: 2px solid var(--primary)');
  });

  it('puts the stage word in the stage\'s own ink', () => {
    for (const stage of ['concept', 'prototype', 'beta', 'live']) {
      expect(bodyOf(outside, `.hatch-readiness-row__stage--${stage}`)).toContain(`color: var(--trl-${stage}-ink)`);
    }
  });

  it('sets the level in tabular figures', () => {
    expect(bodyOf(outside, '.hatch-readiness-row__number')).toContain('font-variant-numeric: tabular-nums');
  });

  it('draws an area under another on a faint ground', () => {
    expect(bodyOf(outside, '.hatch-readiness-row--under')).toContain('background: var(--bg)');
  });

  it('marks an open row with a primary edge', () => {
    expect(bodyOf(outside, '.hatch-readiness-row--open')).toContain('box-shadow: inset 3px 0 0 var(--primary)');
  });

  it('redraws a changed level at once: neither a bar\'s cells nor a row\'s level has a transition', () => {
    const levelRules = rulesIn(css).filter((rule) =>
      rule.selectors.some((s) => /\.hatch-trl-bar|\.hatch-readiness-row__(level|number|stage|bar)/.test(s)),
    );
    expect(levelRules.length).toBeGreaterThan(0);
    for (const rule of levelRules) expect(rule.body).not.toMatch(/transition|animation/);
  });

  it('edges the level\'s meaning in its stage\'s colour', () => {
    for (const stage of ['concept', 'prototype', 'beta', 'live']) {
      expect(bodyOf(outside, `.hatch-readiness-cap-form > .hatch-readiness-means--${stage}`)).toContain(
        `border-left-color: var(--trl-${stage})`,
      );
    }
  });

  it('lays History and Capabilities side by side', () => {
    expect(bodyOf(outside, '.hatch-readiness-detail')).toMatch(/grid-template-columns: minmax\(0, 1fr\) minmax\(0, [\d.]+fr\)/);
  });

  it('opens the detail at the house\'s transition, and not at all under reduced motion', () => {
    expect(bodyOf(outside, '.hatch-readiness-detail')).toContain('animation: hatch-readiness-detail-open var(--transition)');
    const reducedMotionAt = css.indexOf('@media (prefers-reduced-motion: reduce)', css.indexOf('.hatch-readiness-detail {'));
    expect(reducedMotionAt).toBeGreaterThan(-1);
  });
});

describe('the chart on a phone', () => {
  it('sets the bands two by two and drops the heads and the dots', () => {
    expect(bodyOf(phone, '.hatch-readiness-bands')).toContain('grid-template-columns: repeat(2, minmax(0, 1fr))');
    expect(bodyOf(phone, '.hatch-readiness-heads')).toContain('display: none');
    expect(bodyOf(phone, '.hatch-readiness-dots')).toContain('display: none');
  });

  it('puts the level at the right, the bar under the name and the bar thin', () => {
    expect(bodyOf(phone, '.hatch-readiness-row__line')).toContain('grid-template-columns: minmax(0, 1fr) auto');
    expect(bodyOf(phone, '.hatch-readiness-row__level')).toContain('grid-column: 2');
    expect(bodyOf(phone, '.hatch-readiness-row__bar')).toContain('grid-column: 1 / -1');
    expect(bodyOf(phone, '.hatch-readiness-row .hatch-trl-bar__cell')).toContain('height: 6px');
  });

  it('gives a moved area a line under the bar at least 44px tall, and an unmoved one none', () => {
    expect(bodyOf(phone, '.hatch-readiness-row__since')).toContain('grid-column: 1 / -1');
    expect(bodyOf(phone, '.hatch-readiness-row__since')).toContain('min-height: 44px');
    expect(bodyOf(phone, '.hatch-readiness-row__since--none')).toContain('display: none');
    for (const part of ['.hatch-readiness-since', '.hatch-readiness-since-item', '.hatch-readiness-since-date input']) {
      expect(bodyOf(phone, part)).toContain('min-height: 44px');
    }
  });

  it('stacks History and Capabilities', () => {
    expect(bodyOf(phone, '.hatch-readiness-detail')).toContain('grid-template-columns: minmax(0, 1fr)');
  });

  it('makes every press at least 44px tall', () => {
    expect(bodyOf(phone, '.hatch-readiness-link')).toContain('min-height: 44px');
    expect(bodyOf(phone, '.hatch-readiness-scale__toggle')).toContain('min-height: 44px');
    for (const part of [
      '.hatch-readiness-row__title',
      '.hatch-readiness-detail__show-all',
      '.hatch-readiness-detail__cap-links a',
      '.hatch-btn.hatch-readiness-areafoot__press',
      '.hatch-btn.hatch-readiness-cap-press',
      '.hatch-readiness-cap-form .hatch-btn',
      '.hatch-readiness-cap-form input',
      '.hatch-readiness-cap-form select',
      '.hatch-readiness-cap-remove .hatch-btn',
      '.hatch-readiness-add',
    ]) {
      expect(bodyOf(phone, part)).toContain('min-height: 44px');
    }
  });

  it('keeps the This area line across both columns of the detail, and the presses on one wrapping row', () => {
    expect(bodyOf(outside, '.hatch-readiness-areafoot')).toContain('grid-column: 1 / -1');
    expect(bodyOf(outside, '.hatch-readiness-areafoot__row')).toContain('flex-wrap: wrap');
  });

  it('stacks the scale so nothing scrolls sideways', () => {
    expect(bodyOf(phone, '.hatch-readiness-scale__table')).toContain('display: block');
  });
});

describe('on paper', () => {
  it('grows the shell with the chart instead of scrolling it', () => {
    for (const part of [
      'html:has(.hatch-readiness-page)',
      'body:has(.hatch-readiness-page)',
      '#root:has(.hatch-readiness-page)',
      '.hatch-app:has(.hatch-readiness-page)',
      '.hatch-content:has(.hatch-readiness-page)',
    ]) {
      const body = bodyOf(print, part);
      expect(body).toContain('height: auto');
      expect(body).toContain('overflow: visible');
    }
    expect(bodyOf(print, '.hatch-readiness-page')).toContain('overflow: visible');
  });

  it('hides the Since press and its note, and keeps what moved', () => {
    expect(bodyOf(print, '.hatch-readiness-since')).toContain('display: none');
    expect(bodyOf(print, '.hatch-readiness-since-note')).toContain('display: none');
    expect(bodyOf(print, '.hatch-readiness-row__since')).not.toContain('display: none');
  });

  it('hides the nav, the chicklets, a dot\'s tooltip, the Add an area press, the open detail and the scale', () => {
    for (const part of [
      '.hatch-app:has(.hatch-readiness-page) > .hatch-topbar',
      '.hatch-app:has(.hatch-readiness-page) > .hatch-newer-hatch-notice',
      '.hatch-app:has(.hatch-readiness-page) > .hatch-pull-indicator',
      'body:has(.hatch-readiness-page) .hatch-confirmations',
      '.hatch-readiness-link',
      '.hatch-readiness-scale__toggle',
      '.hatch-readiness-dot::after',
      '.hatch-readiness-add',
      '.hatch-readiness-detail',
      '.hatch-readiness-scale',
    ]) {
      expect(bodyOf(print, part)).toContain('display: none');
    }
  });

  it('breaks only between rows, band heads and the legend, never inside one', () => {
    for (const part of ['.hatch-readiness-row', '.hatch-readiness-project__head', '.hatch-readiness-legend', '.hatch-readiness-about']) {
      expect(bodyOf(print, part)).toContain('break-inside: avoid');
    }
    for (const part of ['.hatch-readiness-top', '.hatch-readiness-heads', '.hatch-readiness-project__head']) {
      expect(bodyOf(print, part)).toContain('break-after: avoid');
    }
  });

  it('keeps every fill\'s colour', () => {
    expect(bodyOf(print, '.hatch-readiness-page *')).toContain('print-color-adjust: exact');
  });

  it('sets no page size: that is global, not the chart\'s to decide', () => {
    expect(print).not.toContain('@page');
  });
});

describe('a goal', () => {
  it('hatches the gap in the warning tint, as a background so it prints', () => {
    for (const source of [bodyOf(outside, '.hatch-trl-bar__cell--gap'), bodyOf(outside, '.hatch-readiness-legend__gap')]) {
      expect(source).toContain('repeating-linear-gradient( 135deg, var(--warn-bg) 0 3px, color-mix(in srgb, var(--warn) 45%, transparent) 3px 5px )');
    }
  });

  it('marks the goal cell at its right edge, 2px by 22px, in ink, warning once past and success once met', () => {
    const mark = bodyOf(outside, '.hatch-trl-bar__cell--goal::after');
    expect(mark).toContain('right: 0');
    expect(mark).toContain('width: 2px');
    expect(mark).toContain('height: 22px');
    expect(mark).toContain('var(--primary-ink)');
    expect(bodyOf(outside, '.hatch-trl-bar__cell--goal-past::after')).toContain('var(--warn)');
    expect(bodyOf(outside, '.hatch-trl-bar__cell--goal-met::after')).toContain('var(--success)');
  });

  it('inks the label as the mark is, and the lead\'s past part in the warning ink', () => {
    expect(bodyOf(outside, '.hatch-readiness-goalline__label')).toContain('color: var(--primary-ink)');
    expect(bodyOf(outside, '.hatch-readiness-goalline__label--past')).toContain('var(--warn-ink)');
    expect(bodyOf(outside, '.hatch-readiness-goalline__label--met')).toContain('var(--success-ink)');
    expect(bodyOf(outside, '.hatch-readiness-lead__warn')).toContain('var(--warn-ink)');
  });

  it('draws the label over nine columns and grows only a row with a goal', () => {
    expect(bodyOf(outside, '.hatch-readiness-goalline')).toContain('repeat(9, minmax(0, 1fr))');
    expect(bodyOf(outside, '.hatch-readiness-row__bar--goal')).toContain('padding-top: calc(');
    expect(bodyOf(outside, '.hatch-readiness-row__bar')).not.toContain('calc(');
  });

  it('on a phone hides the label and makes the mark the strip\'s own 6px', () => {
    expect(bodyOf(phone, '.hatch-readiness-goalline')).toContain('display: none');
    expect(bodyOf(phone, '.hatch-trl-bar__cell--goal::after')).toContain('height: 6px');
    expect(bodyOf(phone, '.hatch-readiness-row__bar--goal')).toContain('padding-top: 0');
  });

  it('keeps the left column a flex column in the two-column detail, and prints the hatch', () => {
    expect(bodyOf(outside, '.hatch-readiness-detail__left')).toContain('flex-direction: column');
    expect(bodyOf(print, '.hatch-readiness-page *')).toContain('print-color-adjust: exact');
  });
});

describe('a note on a row', () => {
  it('is a block 2px under the sentence, its byline bold and muted, a fresh one in the ink and a stale one left muted', () => {
    expect(bodyOf(outside, '.hatch-readiness-row__note').trim()).toBe('display: block; margin-top: 2px;');
    expect(bodyOf(outside, '.hatch-readiness-row__note strong').trim()).toBe('font-weight: 700; color: var(--muted);');
    expect(bodyOf(outside, '.hatch-readiness-row__note--fresh').trim()).toBe('color: var(--ink);');
    expect(bodyOf(outside, '.hatch-readiness-row__note--stale').trim()).toBe('');
  });

  it('has its field at least 44px tall on a phone', () => {
    expect(bodyOf(phone, '.hatch-readiness-cap-form textarea')).toContain('min-height: 44px');
  });
});

describe('the draft mark', () => {
  it('is the pill in size, dashed and unfilled, in tokens', () => {
    const body = bodyOf(outside, '.hatch-readiness-detail__cap-draft');

    expect(body).toContain('padding: 2px var(--sp-2);');
    expect(body).toContain('border: 1px dashed var(--line);');
    expect(body).toContain('border-radius: var(--r-pill);');
    expect(body).toContain('color: var(--muted);');
    expect(body).not.toContain('background');
    expect(body).not.toContain('#');
  });

  it('wraps under a long name rather than squeeze it on a phone', () => {
    expect(bodyOf(outside, '.hatch-readiness-detail__cap-head')).toContain('flex-wrap: wrap;');
  });
});

describe('a product area\u2019s own page', () => {
  it('runs the way to it across the head of the open detail', () => {
    expect(bodyOf(outside, '.hatch-readiness-detail__open')).toContain('grid-column: 1 / -1');
  });

  it('draws its lines in the house\u2019s ink, unfilled, so both themes hold', () => {
    expect(bodyOf(outside, '.hatch-product-line path')).toContain('fill: none');
    expect(bodyOf(outside, '.hatch-product-line path')).toContain('stroke: var(--primary)');
    expect(bodyOf(outside, '.hatch-product-page__change--down')).toContain('color: var(--danger-ink)');
  });

  it('gives every press a 44px height on a phone', () => {
    for (const press of ['.hatch-product-page__tabs .hatch-segmented__part', '.hatch-product-page__card a', '.hatch-product-page .hatch-btn', '.hatch-readiness-link']) {
      expect(bodyOf(phone, press)).toContain('min-height: 44px');
    }
  });
});
