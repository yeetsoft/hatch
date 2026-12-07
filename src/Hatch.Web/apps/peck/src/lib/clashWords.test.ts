import { describe, expect, it } from 'vitest';
import { CLASH_FIELDS } from '../keep/changes';
import { clashHeading, CLASH_VERBS, FIELD_NAMES } from './clashWords';

describe('the line over a clash', () => {
  it.each([
    ['title', 'You and Theo both renamed'],
    ['description', 'You and Theo both edited the notes'],
    ['specification', 'You and Theo both edited the specification'],
    ['dueAt', 'You and Theo both changed the due date'],
    ['askedBy', 'You and Theo both changed who asked'],
    ['source', 'You and Theo both changed where it came from'],
    ['leftOutOfReport', "You and Theo both changed whether the client's report names it"],
    ['state', 'You and Theo both changed its state'],
    ['assignee', 'You and Theo both changed who has it'],
  ] as const)('says %s as "%s"', (field, heading) => {
    expect(clashHeading(field, 'Theo')).toBe(heading);
  });

  it('says someone where Hatch did not say who', () => {
    expect(clashHeading('title', null)).toBe('You and someone both renamed');
  });

  it('has words for every field a clash can hold', () => {
    for (const field of CLASH_FIELDS) {
      expect(CLASH_VERBS[field]).toBeTruthy();
      expect(FIELD_NAMES[field]).toBeTruthy();
    }
  });
});
