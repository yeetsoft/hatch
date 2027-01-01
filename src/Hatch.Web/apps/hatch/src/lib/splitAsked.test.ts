import { describe, expect, it } from 'vitest';
import { splitAskedWords } from './splitAsked';

const now = new Date('2026-12-10T12:00:00Z');
const marked = { splitAskedAt: '2026-12-10T11:55:00Z', splitAskedQuestion: 'Which terms?\nThe second line.' };

describe('splitAskedWords', () => {
  it('says nothing of a ticket that is not marked', () => {
    expect(splitAskedWords({}, now)).toBeNull();
    expect(splitAskedWords({ splitAskedAt: null, splitAskedQuestion: 'x' }, now)).toBeNull();
  });

  it('says the question, who asked and how long ago', () => {
    const words = splitAskedWords({ ...marked, splitAskedBy: 'Cass Nebula' }, now)!;

    expect(words.mark).toBe('to be split');
    expect(words.hover).toBe('Waiting to be split at: Which terms?');
    expect(words.lead).toBe('Waiting to be split at:');
    expect(words.question).toBe('Which terms?\nThe second line.');
    expect(words.asked).toMatch(/^Asked .*ago by Cass Nebula\.$/);
    expect(words.held).toBeNull();
  });

  it('names nobody where the read says nobody, and carries the server\'s sentence', () => {
    const words = splitAskedWords({ ...marked, splitHeld: 'No row splits here.' }, now)!;

    expect(words.asked).not.toContain(' by ');
    expect(words.held).toBe('No row splits here.');
  });

  it('still says it waits where the question is gone', () => {
    const words = splitAskedWords({ splitAskedAt: marked.splitAskedAt }, now)!;

    expect(words.hover).toBe('Waiting to be split');
    expect(words.question).toBeNull();
  });
});
