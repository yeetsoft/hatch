import { describe, expect, it } from 'vitest';
import { NO_TITLE, TITLE_AT_REST, titleOutcome, titleStep, type TitleState } from './titleEdit';

describe('titleOutcome', () => {
  it.each(['enter', 'blur'] as const)('saves a new title, trimmed, on %s', (how) => {
    expect(titleOutcome('Buy seed', '  Buy more seed ', how)).toEqual({ kind: 'save', to: 'Buy more seed' });
  });

  it.each(['enter', 'blur'] as const)('writes nothing for the same title, even with spaces round it, on %s', (how) => {
    expect(titleOutcome('Buy seed', ' Buy seed ', how)).toEqual({ kind: 'keep' });
  });

  it.each(['', '   ', '\n'])('refuses %j on Enter with a sentence and writes nothing', (typed) => {
    expect(titleOutcome('Buy seed', typed, 'enter')).toEqual({ kind: 'refused', sentence: NO_TITLE });
  });

  it('says the sentence the ticket names', () => {
    expect(NO_TITLE).toBe('A todo needs a title.');
  });

  it.each(['', '   '])('puts the old title back, silently, where the field is left as %j', (typed) => {
    expect(titleOutcome('Buy seed', typed, 'blur')).toEqual({ kind: 'keep' });
  });
});

describe('titleStep', () => {
  const open = (current = 'Buy seed') => titleStep(TITLE_AT_REST, current, { kind: 'open' }).state;
  const typed = (state: TitleState, text: string, current = 'Buy seed') => titleStep(state, current, { kind: 'type', text }).state;

  it('opens on the title as it stands', () => {
    expect(open()).toEqual({ editing: true, draft: 'Buy seed', error: null });
  });

  it('saves a new title on Enter, shuts, and puts the focus back on the title', () => {
    const step = titleStep(typed(open(), 'Buy oats'), 'Buy seed', { kind: 'enter' });

    expect(step).toEqual({ state: { editing: false, draft: 'Buy seed', error: null }, save: 'Buy oats', refocus: true });
  });

  it('saves a new title on leaving, and leaves the focus where the person put it', () => {
    const step = titleStep(typed(open(), 'Buy oats'), 'Buy seed', { kind: 'blur' });

    expect(step.save).toBe('Buy oats');
    expect(step.refocus).toBe(false);
    expect(step.state.editing).toBe(false);
  });

  it('puts the old title back on Escape and writes nothing, whatever was typed', () => {
    const step = titleStep(typed(open(), 'Buy oats'), 'Buy seed', { kind: 'escape' });

    expect(step).toEqual({ state: { editing: false, draft: 'Buy seed', error: null }, save: null, refocus: true });
  });

  it('writes nothing for a title that did not change', () => {
    expect(titleStep(open(), 'Buy seed', { kind: 'enter' }).save).toBeNull();
    expect(titleStep(open(), 'Buy seed', { kind: 'blur' }).save).toBeNull();
  });

  it('refuses an empty title on Enter with its sentence, stays open, and writes nothing', () => {
    const step = titleStep(typed(open(), '   '), 'Buy seed', { kind: 'enter' });

    expect(step.save).toBeNull();
    expect(step.state).toEqual({ editing: true, draft: '   ', error: 'A todo needs a title.' });
  });

  it('clears the sentence once the person types again', () => {
    const refused = titleStep(typed(open(), ''), 'Buy seed', { kind: 'enter' }).state;

    expect(typed(refused, 'B').error).toBeNull();
  });

  it('puts the old title back, and writes nothing, where the field is left empty', () => {
    const step = titleStep(typed(open(), ''), 'Buy seed', { kind: 'blur' });

    expect(step).toEqual({ state: { editing: false, draft: 'Buy seed', error: null }, save: null, refocus: false });
  });

  it('turns a newline into a space, so a title is one line', () => {
    expect(typed(open(), 'Buy\nseed').draft).toBe('Buy seed');
  });

  it('ignores everything but a tap while it is shut', () => {
    expect(titleStep(TITLE_AT_REST, 'Buy seed', { kind: 'blur' })).toEqual({ state: TITLE_AT_REST, save: null, refocus: false });
  });
});
