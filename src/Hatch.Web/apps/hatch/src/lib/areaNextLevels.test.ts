import { describe, expect, it } from 'vitest';
import { byLevel, cardsOf, decidedSentence, draftsOf, raiseTo, standing } from './areaNextLevels';
import type { Decision } from './areaNextLevels';
import type { ReadinessCapability } from '../types';

const cap = (id: number, level: number, over: Partial<ReadinessCapability> = {}): ReadinessCapability => ({
  id,
  shortName: `Cap ${id}`,
  name: null,
  statement: `statement ${id}`,
  howToTell: 'run it',
  level,
  state: 'does_not_hold',
  stage: 'not_started',
  waitsOnPerson: false,
  newestVerdict: null,
  stoppedHoldingAt: null,
  ambitionKey: null,
  ambitionTitle: null,
  servedBy: [],
  draft: true,
  ...over,
});

const area = (...capabilities: ReadinessCapability[]) => ({ capabilities });
const decide = (...pairs: [number, Decision][]) => new Map(pairs);

describe('the drafts of an area', () => {
  it('are the capabilities flagged as drafts, lowest level first', () => {
    const read = area(cap(3, 6), cap(1, 5), cap(2, 5), cap(9, 4, { draft: false }));

    expect(draftsOf(read).map((d) => [d.id, d.level])).toEqual([
      [1, 5],
      [2, 5],
      [3, 6],
    ]);
    expect(draftsOf(area(cap(1, 2, { draft: false })))).toEqual([]);
  });

  it('are grouped by level for the page', () => {
    const read = area(cap(1, 5), cap(2, 5), cap(3, 6));
    const groups = byLevel(cardsOf(draftsOf(read), read, new Map()));

    expect(groups.map((g) => [g.level, g.cards.map((c) => c.id)])).toEqual([
      [5, [1, 2]],
      [6, [3]],
    ]);
  });
});

describe('the cards', () => {
  const first = area(cap(1, 5), cap(2, 5), cap(3, 6));
  const held = draftsOf(first);

  it('carry what was decided of each', () => {
    const cards = cardsOf(held, first, decide([1, 'kept'], [2, 'edited']));

    expect(cards.map((c) => c.decision)).toEqual(['kept', 'edited', null]);
  });

  it('read a draft that has left the area as dropped, and keep it on screen', () => {
    const after = area(cap(1, 5), cap(2, 5, { draft: false }));
    const cards = cardsOf(held, after, decide([2, 'edited']));

    expect(cards.map((c) => [c.id, c.decision, c.capability === null])).toEqual([
      [1, null, false],
      [2, 'edited', false],
      [3, 'dropped', true],
    ]);
    expect(cards[2].level).toBe(6);
    expect(cards[2].shortName).toBe('Cap 3');
  });

  it('follow an edit that moved a draft to another level', () => {
    const moved = area(cap(1, 7, { draft: false }), cap(2, 5), cap(3, 6));

    expect(cardsOf(held, moved, decide([1, 'edited'])).map((c) => [c.id, c.level])).toEqual([
      [2, 5],
      [3, 6],
      [1, 7],
    ]);
  });

  it('count the ones not dropped as standing', () => {
    const after = area(cap(1, 5));

    expect(standing(cardsOf(held, after, new Map()))).toBe(1);
  });
});

describe('the footer sentence', () => {
  const read = area(cap(1, 5), cap(2, 5), cap(3, 6));
  const held = draftsOf(read);

  it('is null while nothing is decided', () => {
    expect(decidedSentence(cardsOf(held, read, new Map()), 'Level')).toBeNull();
  });

  it('counts what was kept and what was dropped, level by level', () => {
    const after = area(cap(1, 5), cap(2, 5));
    const cards = cardsOf(held, after, decide([1, 'kept'], [2, 'kept']));

    expect(decidedSentence(cards, 'Level')).toBe('2 kept at Level 5, 1 dropped at Level 6');
  });

  it('counts an edited draft as kept, and uses the project’s word for a level', () => {
    const after = area(cap(1, 5, { draft: false }), cap(2, 5), cap(3, 6));
    const cards = cardsOf(held, after, decide([1, 'edited']));

    expect(decidedSentence(cards, 'TRL')).toBe('1 kept at TRL 5');
  });
});

describe('the level raising the goal would set', () => {
  const read = area(cap(1, 5), cap(2, 6));
  const held = draftsOf(read);

  it('is the highest level kept or edited', () => {
    expect(raiseTo(cardsOf(held, read, decide([1, 'kept'])), null)).toBe(5);
    expect(raiseTo(cardsOf(held, read, decide([1, 'kept'], [2, 'edited'])), { level: 3 })).toBe(6);
  });

  it('is null where nothing is kept, only dropped ones are left, or the goal already covers it', () => {
    expect(raiseTo(cardsOf(held, read, new Map()), null)).toBeNull();
    expect(raiseTo(cardsOf(held, area(), new Map()), null)).toBeNull();
    expect(raiseTo(cardsOf(held, read, decide([1, 'kept'])), { level: 5 })).toBeNull();
  });
});
