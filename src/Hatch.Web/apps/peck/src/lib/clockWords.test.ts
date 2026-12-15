import { describe, expect, it } from 'vitest';
import { outcomeSentence } from './clockWords';

describe('outcomeSentence', () => {
  it('says nothing where it worked', () => {
    expect(outcomeSentence('in', { kind: 'ok' })).toBeNull();
  });

  it('says each call needs signal in its own words', () => {
    expect(outcomeSentence('in', { kind: 'needs-signal' })).toBe('Clocking in needs signal.');
    expect(outcomeSentence('out', { kind: 'needs-signal' })).toBe('Clocking out needs signal.');
    expect(outcomeSentence('start', { kind: 'needs-signal' })).toBe('Moving the start needs signal.');
    expect(outcomeSentence('end', { kind: 'needs-signal' })).toBe('Moving the end needs signal.');
    expect(outcomeSentence('rounding', { kind: 'needs-signal' })).toBe('Round hours needs signal.');
    expect(outcomeSentence('note', { kind: 'needs-signal' })).toBe('Saving a note needs signal.');
    expect(outcomeSentence('session', { kind: 'needs-signal' })).toBe('Saving the session needs signal.');
    expect(outcomeSentence('remove', { kind: 'needs-signal' })).toBe('Deleting the session needs signal.');
    expect(outcomeSentence('noteRemove', { kind: 'needs-signal' })).toBe('Deleting a note needs signal.');
    expect(outcomeSentence('lineRemove', { kind: 'needs-signal' })).toBe('Deleting a todo line needs signal.');
    expect(outcomeSentence('add', { kind: 'needs-signal' })).toBe('Adding a session needs signal.');
  });

  it('reads out the sentence Hatch gave', () => {
    expect(outcomeSentence('start', { kind: 'refused', sentence: 'That would run into another session.' })).toBe('That would run into another session.');
  });

  it('says a sign-out and a failure plainly', () => {
    expect(outcomeSentence('in', { kind: 'signed-out' })).toMatch(/signed you out/);
    expect(outcomeSentence('in', { kind: 'failed' })).toMatch(/could not/);
  });
});
