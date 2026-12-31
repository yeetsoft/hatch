/* The Parking Lot is rows of the board's own grid, and what makes it behave is
   all in App.css: which row each thing takes, that the closed and open tracks
   can slide into one another, and that a card in the lot keeps its full ink.
   There is no DOM in this runner to draw it in, so the rules are read as text,
   the way boardNarrowCss.test.ts reads them. The browser case
   (BoardParkingLotTests) measures the drawn result. */
/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

const css = readFileSync(new URL('../App.css', import.meta.url), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations of the rules whose selector list names exactly `selector`,
    merged, later winning. */
function declarationsOf(selector: string): Record<string, string> {
  const props: Record<string, string> = {};
  for (const [, selectors, body] of css.matchAll(/(?<=^|[;}])\s*([^{};@]+)\{([^{}]*)\}/g)) {
    if (!selectors.split(',').some((s) => s.trim().replace(/\s+/g, ' ') === selector)) continue;
    for (const statement of body.split(';')) {
      const colon = statement.indexOf(':');
      if (colon !== -1) props[statement.slice(0, colon).trim()] = statement.slice(colon + 1).trim().replace(/\s+/g, ' ');
    }
  }
  return props;
}

/** A track list as its tracks, `minmax(0, 3fr)` kept whole. */
const tracks = (value: string): string[] => value.match(/minmax\([^)]*\)|\S+/g) ?? [];
const kind = (track: string): string => track.replace(/[\d.]+fr/, 'fr');

describe('the Parking Lot rows', () => {
  for (const [name, board] of [
    ['a board', '.hatch-board--lot'],
    ['a board with a WIP band', '.hatch-board--wip.hatch-board--lot'],
  ] as const) {
    it(`slides between closed and open on ${name}: the same tracks, written the same way`, () => {
      const closed = tracks(declarationsOf(board)['grid-template-rows']);
      const open = tracks(declarationsOf(`${board}.hatch-board--lot-open`)['grid-template-rows']);
      expect(open.map(kind)).toEqual(closed.map(kind));
      expect(closed.at(-1)).toBe('minmax(0, 0fr)');
      expect(open.slice(-3)).toEqual(['minmax(0, 3fr)', 'auto', 'minmax(0, 2fr)']);
    });

    it(`names a row for the columns, the strip and the cells on ${name}`, () => {
      const rows = [
        declarationsOf(`${board} > .hatch-column`)['grid-row'],
        declarationsOf(`${board} > .hatch-lot-head`)['grid-row'],
        declarationsOf(`${board} > .hatch-lot-cells > .hatch-lot-cell`)['grid-row'],
      ].map(Number);
      expect(rows[1]).toBe(rows[0] + 1);
      expect(rows[2]).toBe(rows[1] + 1);
    });
  }

  it('animates the rows, and not under prefers-reduced-motion', () => {
    expect(declarationsOf('.hatch-board').transition).toBe('grid-template-columns 150ms ease, grid-template-rows 150ms ease');
    expect(css).toMatch(/@media \(prefers-reduced-motion: reduce\) \{\s*\.hatch-board \{\s*transition: none;/);
    expect(declarationsOf('.hatch-lot-head').transition).not.toMatch(/all|margin/);
  });

  it('takes the extra gap back while closed', () => {
    const closed = declarationsOf('.hatch-board--lot:not(.hatch-board--lot-open) > .hatch-lot-head');
    expect(closed['margin-bottom']).toBe('calc(-1 * var(--sp-3))');
  });

  it('keeps full ink on a card the board fades elsewhere', () => {
    for (const faded of ['.hatch-card', '.hatch-card.paused', '.hatch-card.waiting']) {
      expect(declarationsOf(`.hatch-lot-cell ${faded}`).opacity).toBe('1');
    }
  });

  it('keeps full ink in the stacked section too', () => {
    for (const faded of ['.hatch-card', '.hatch-card.paused', '.hatch-card.waiting']) {
      expect(declarationsOf(`.hatch-lot-section ${faded}`).opacity).toBe('1');
    }
  });

  it('gives the stacked head a thumb’s height, and the section its own', () => {
    expect(declarationsOf('.hatch-lot-section > .hatch-column-head')['min-height']).toBe('44px');
    expect(declarationsOf('.hatch-lot-section').flex).toBe('none');
  });

  it('gives each cell its own scroll, and no box to the wrapper', () => {
    expect(declarationsOf('.hatch-lot-cell')['overflow-y']).toBe('auto');
    expect(declarationsOf('.hatch-lot-cells').display).toBe('contents');
  });
});

describe('the parked mark and line', () => {
  it('draws the mark at full ink on the grey the paused pill uses, which reads in both themes', () => {
    const mark = declarationsOf('.hatch-card-parked');
    expect(mark.color).toBe('var(--ink)');
    expect(mark.background).toBe(declarationsOf('.hatch-card-expedited.paused').background);
  });

  it('draws the line muted, with a dashed edge', () => {
    const line = declarationsOf('.hatch-parked-line');
    expect(line.color).toBe('var(--muted)');
    expect(line.border).toMatch(/^1px dashed/);
  });
});
