import { describe, expect, it } from 'vitest';
import { barShape, FOLD_SLACK, LAST_STEP, learn, pickStep } from './barFold';
import type { FoldTable } from './barFold';

/* What the bar needs at each step, widest first. Steps 4 and 8 save nothing, as
   they do with no battery. */
const NEEDS = [900, 800, 620, 580, 580, 520, 380, 300, 300, 260];

/** Measures and steps as the meter does, until the step stops moving. */
function settle(needs: number[], available: number, from: number): { step: number; table: FoldTable } {
  let table: FoldTable | null = null;
  let step = from;
  for (let turn = 0; turn < 50; turn += 1) {
    table = learn(table, step, needs[step]);
    const next = pickStep(table, available);
    if (next === step) return { step, table };
    step = next;
  }
  throw new Error(`no step settles in ${available}px from ${from}`);
}

const firstThatFits = (needs: number[], available: number) => {
  const found = needs.findIndex((need) => need + FOLD_SLACK <= available);
  return found === -1 ? LAST_STEP : found;
};

describe('barShape', () => {
  it('folds nothing at step 0 and everything at the last', () => {
    expect(barShape(0)).toEqual({
      cluster: true,
      groupsFolded: false,
      newWord: true,
      batterySquare: false,
      attentionSmall: false,
      head: false,
      scopeCompact: false,
      batteryFolded: false,
      robotFolded: false,
    });
    expect(barShape(LAST_STEP)).toEqual({
      cluster: false,
      groupsFolded: true,
      newWord: false,
      batterySquare: true,
      attentionSmall: true,
      head: true,
      scopeCompact: true,
      batteryFolded: true,
      robotFolded: true,
    });
  });

  it('folds one more thing at each step, in the bar\'s order', () => {
    const order = [
      'cluster', 'groupsFolded', 'newWord', 'batterySquare', 'attentionSmall',
      'head', 'scopeCompact', 'batteryFolded', 'robotFolded',
    ] as const;
    for (let step = 1; step <= LAST_STEP; step += 1) {
      const before = barShape(step - 1);
      const after = barShape(step);
      expect(order.filter((flag) => before[flag] !== after[flag])).toEqual([order[step - 1]]);
    }
  });
});

describe('learn', () => {
  it('keeps what a step saves from two neighbouring measures, either way round', () => {
    const down = learn(learn(null, 1, 800), 2, 620);
    expect(down.saves[2]).toBe(180);
    const up = learn(learn(null, 2, 620), 1, 800);
    expect(up.saves[2]).toBe(180);
  });

  it('keeps the savings it has when a step is measured again', () => {
    const table = learn(learn(learn(null, 1, 800), 2, 620), 2, 640);
    expect(table.saves[2]).toBe(180);
    expect(table.need).toBe(640);
  });
});

describe('pickStep', () => {
  for (const from of [0, LAST_STEP]) {
    it(`settles on the first step that fits, from step ${from}`, () => {
      for (let available = 200; available <= 1000; available += 1) {
        expect(settle(NEEDS, available, from).step, `${available}px`).toBe(firstThatFits(NEEDS, available));
      }
    });
  }

  it('fits with the slack to spare and not with a px less', () => {
    expect(settle(NEEDS, NEEDS[2] + FOLD_SLACK, 0).step).toBe(2);
    expect(settle(NEEDS, NEEDS[2] + FOLD_SLACK - 1, 0).step).toBe(3);
  });

  it('unfolds again as the room comes back, and probes a step it never measured', () => {
    const { table } = settle(NEEDS, 400, 0);
    expect(pickStep(table, 400)).toBe(table.step);
    expect(pickStep(table, 1000)).toBe(table.step - 1);
    expect(pickStep({ step: 5, need: 520, saves: [] }, 600)).toBe(4);
  });
});
