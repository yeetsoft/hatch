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

const counts = { delivered: 4, 'in-progress': 1, 'not-started': 2 };
const withGoal = (level: number, goal: { level: number; by: string | null; met: boolean; pastDate: boolean }) =>
  renderToStaticMarkup(<TrlBar level={level} counts={counts} goal={goal} />);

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

  it('hatches the cells above the level up to the goal and marks the goal cell', () => {
    const html = withGoal(5, { level: 7, by: '2027-06-30', met: false, pastDate: false });

    expect(cells(html)).toEqual([
      ...Array(5).fill(filled('prototype')),
      'hatch-trl-bar__cell hatch-trl-bar__cell--gap',
      'hatch-trl-bar__cell hatch-trl-bar__cell--gap hatch-trl-bar__cell--goal',
      EMPTY,
      EMPTY,
    ]);
    expect(html).toContain('goal 7 by 30 June;');
  });

  it('marks a goal past its day and says so', () => {
    const html = withGoal(4, { level: 6, by: '2026-12-15', met: false, pastDate: true });

    expect(cells(html)[5]).toBe('hatch-trl-bar__cell hatch-trl-bar__cell--gap hatch-trl-bar__cell--goal hatch-trl-bar__cell--goal-past');
    expect(html).toContain('goal 6 by 15 December, past its date;');
  });

  it('marks a goal met on its own filled cell, with no hatch', () => {
    const html = withGoal(7, { level: 7, by: null, met: true, pastDate: false });

    expect(cells(html)[6]).toBe(`${filled('live')} hatch-trl-bar__cell--goal hatch-trl-bar__cell--goal-met`);
    expect(html).not.toContain('--gap');
    expect(html).toContain('goal 7, met;');
  });

  it('draws no goal where there is none', () => {
    expect(draw(5)).not.toContain('--goal');
    expect(draw(5)).not.toContain('goal ');
  });
});

describe('TrlBar for a project with a ladder', () => {
  it('says Level and the ladder\'s stage name to a screen reader', () => {
    const html = renderToStaticMarkup(<TrlBar level={2} counts={counts} label="Level" stageName="Ideas" />);

    expect(html).toContain('aria-label="Level 2 of 9, Ideas;');
  });

  it('keeps the colour of the house stage', () => {
    const html = renderToStaticMarkup(<TrlBar level={2} counts={counts} label="Level" stageName="Ideas" />);

    expect(cells(html).slice(0, 2)).toEqual([filled('concept'), filled('concept')]);
  });
});
