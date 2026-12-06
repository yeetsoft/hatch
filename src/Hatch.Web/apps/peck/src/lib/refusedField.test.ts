import { describe, expect, it } from 'vitest';
import { refusedField } from './refusedField';

describe('refusedField', () => {
  it('puts a key already taken beside the key', () => {
    expect(refusedField(409, 'ABC is already taken')).toBe('key');
  });

  it('puts a 400 that says key beside the key', () => {
    expect(refusedField(400, 'a list key is two to six letters or digits starting with a letter - not "1"')).toBe('key');
    expect(refusedField(400, 'ALL is kept for the route that lists every list')).toBe('key');
  });

  it('puts the rest beside the name', () => {
    expect(refusedField(400, 'a list needs a name')).toBe('name');
    expect(refusedField(400, 'a list name is at most 120 characters')).toBe('name');
  });
});
