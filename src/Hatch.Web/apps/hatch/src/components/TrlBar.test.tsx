import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { TrlBar } from './TrlBar';

/* A static render, as AmbitionCards.test.tsx does: no jsdom here. How the cells
   look is for the driver. */
const draw = (level: number) =>
  renderToStaticMarkup(<TrlBar level={level} counts={{ delivered: 4, 'in-progress': 1, 'not-started': 2 }} />);

const cells = (html: string) => [...html.matchAll(/<span class="(hatch-trl-bar__cell[^"]*)">/g)].map((m) => m[1]);

const EMPTY = 'hatch-trl-bar__cell';
const filled = (stage: string) => `hatch-trl-bar__cell hatch-trl-bar__cell--${stage}`;

describe('TrlBar', () => {
  it('fills the cells up to the level in the colour of the stage reached', () => {
    expect(cells(draw(5))).toEqual([...Array(5).fill(filled('prototype')), ...Array(4).fill(EMPTY)]);
    expect(cells(draw(8))).toEqual([...Array(8).fill(filled('live')), EMPTY]);
    expect(cells(draw(9))).toEqual(Array(9).fill(filled('live')));
  });

  it('fills none at 0', () => {
    expect(cells(draw(0))).toEqual(Array(9).fill(EMPTY));
  });

  it('is one image, labelled in words', () => {
    const html = draw(5);

    expect(html).toContain('role="img"');
    expect(html).toContain('aria-label="TRL 5 of 9, Prototype; 7 capabilities: 4 hold, 1 in flight, 2 not started."');
    expect(html.match(/aria-label/g)).toHaveLength(1);
  });
});
