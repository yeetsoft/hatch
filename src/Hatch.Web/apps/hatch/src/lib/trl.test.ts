import { describe, expect, it } from 'vitest';
import { CLASS_OF } from './ambitionCards';
import { LOOKS, LOOK_CLASS, LOOK_WORDS, STAGES, barLabel, stageOf } from './trl';

describe('stageOf', () => {
  it('puts each level from 1 to 9 in its stage, and 0 in none', () => {
    const stages = Array.from({ length: 10 }, (_, level) => stageOf(level)?.id ?? null);

    expect(stages).toEqual([
      null,
      'concept',
      'concept',
      'concept',
      'prototype',
      'prototype',
      'beta',
      'live',
      'live',
      'live',
    ]);
  });

  it('names each stage and its levels', () => {
    expect(STAGES.map((stage) => `${stage.word}, ${stage.range}`)).toEqual([
      'Concept, TRL 1 to 3',
      'Prototype, TRL 4 and 5',
      'Beta, TRL 6',
      'Live, TRL 7 to 9',
    ]);
  });
});

describe('barLabel', () => {
  it('says the level, the stage and the capabilities, leaving out a count of none', () => {
    expect(barLabel({ level: 5, counts: { delivered: 4, 'in-progress': 1, waiting: 0, 'not-started': 2 } })).toBe(
      'TRL 5 of 9, Prototype; 7 capabilities: 4 hold, 1 in flight, 2 not started.',
    );
  });

  it('counts every look, so the total is all of them', () => {
    const counts = { delivered: 1, stopped: 1, 'in-progress': 1, waiting: 1, 'not-started': 1 };

    expect(barLabel({ level: 7, counts })).toBe(
      'TRL 7 of 9, Live; 5 capabilities: 1 holds, 1 stopped holding, 1 in flight, 1 waiting on a person, 1 not started.',
    );
  });

  it('says the goal, with its day in words, after the level', () => {
    const counts = { delivered: 4, 'not-started': 2 };
    const goal = { level: 7, by: '2027-06-30', met: false, pastDate: false };

    expect(barLabel({ level: 5, counts, goal })).toBe('TRL 5 of 9, Prototype; goal 7 by 30 June; 6 capabilities: 4 hold, 2 not started.');
    expect(barLabel({ level: 5, counts, goal: { ...goal, pastDate: true } })).toContain('goal 7 by 30 June, past its date;');
    expect(barLabel({ level: 7, counts, goal: { ...goal, met: true } })).toContain('goal 7 by 30 June, met;');
    expect(barLabel({ level: 5, counts, goal: { ...goal, by: null } })).toContain('Prototype; goal 7; 6');
    expect(barLabel({ level: 5, counts: {}, goal })).toBe('TRL 5 of 9, Prototype; goal 7 by 30 June; no capabilities.');
  });

  it('says there is no level yet at 0', () => {
    expect(barLabel({ level: 0, counts: { 'not-started': 1 } })).toBe('No level yet; 1 capability: 1 not started.');
    expect(barLabel({ level: 0, counts: {} })).toBe('No level yet; no capabilities.');
  });
});

describe('the five looks', () => {
  it('each have words and a class of their own', () => {
    expect(new Set(LOOKS.map((look) => LOOK_CLASS[look])).size).toBe(5);
    expect(LOOKS.map((look) => LOOK_WORDS[look])).toEqual([
      'Holds',
      'Stopped holding',
      'In flight',
      'Waiting on a person',
      'Not started',
    ]);
  });

  it("keep the Ambitions page's classes for its four states", () => {
    expect(LOOK_CLASS).toEqual({ ...CLASS_OF, stopped: 'stopped' });
  });
});
