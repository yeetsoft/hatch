import { describe, expect, it } from 'vitest';
import { INHERIT_LEVEL, PRIORITY_LEVELS, PRIORITY_OWN_LEVELS, priorityLandingFocus } from './priority';

const levels = [{ name: 'emergency' }, { name: 'expedited' }, { name: 'normal' }];

describe('priorityLandingFocus', () => {
  it('lands on the entry after the current one', () => {
    expect(priorityLandingFocus(levels, 'emergency')).toBe('expedited');
  });

  it('wraps to the first entry, from the last one', () => {
    expect(priorityLandingFocus(levels, 'normal')).toBe('emergency');
  });

  it('lands on the first entry, from a name the list does not recognise', () => {
    expect(priorityLandingFocus(levels, 'economy')).toBe('emergency');
  });

  it('has nowhere to land on an empty list', () => {
    expect(priorityLandingFocus([], 'normal')).toBeNull();
  });
});

describe('PRIORITY_LEVELS', () => {
  it('are in the band order, highest first', () => {
    expect(PRIORITY_LEVELS.map((level) => level.name)).toEqual([
      'emergency',
      'expedited',
      'normal',
      'low',
      'economy',
      'paused',
    ]);
    expect(PRIORITY_LEVELS.map((level) => level.word)).toEqual([
      'Emergency',
      'Expedited',
      'Normal',
      'Low',
      'Economy',
      'Paused',
    ]);
  });
});


describe('PRIORITY_OWN_LEVELS', () => {
  it('is Inherit, then the six levels in the band order', () => {
    expect(PRIORITY_OWN_LEVELS.map((level) => level.name)).toEqual([
      'inherit',
      'emergency',
      'expedited',
      'normal',
      'low',
      'economy',
      'paused',
    ]);
    expect(PRIORITY_OWN_LEVELS[0]).toBe(INHERIT_LEVEL);
  });

  it('is the only list with Inherit: a level in effect is never inherit', () => {
    expect(PRIORITY_LEVELS.map((level) => level.name)).not.toContain('inherit');
  });
});
