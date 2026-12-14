import { describe, expect, it } from 'vitest';
import { mergeNotes, noteTimeLabel } from './noteList';
import { formatTime } from './formatTime';

const note = (id: string, at: number, text = id) => ({ id, at, text });

describe('mergeNotes', () => {
  it('puts the oldest first, and the lower id first among the same time', () => {
    expect(mergeNotes([note('c', 30), note('a', 10)], [note('b', 10)]).map((one) => one.id)).toEqual(['a', 'b', 'c']);
  });

  it('keeps each id once, the later answer standing', () => {
    expect(mergeNotes([note('a', 10, 'old')], [note('a', 10, 'new')])).toEqual([note('a', 10, 'new')]);
  });
});

describe('noteTimeLabel', () => {
  const now = new Date(2026, 11, 5, 14, 30);

  it('is the time alone for a note of today', () => {
    const at = new Date(2026, 11, 5, 9, 5).getTime();
    expect(noteTimeLabel(at, now)).toBe(formatTime(at));
  });

  it('puts a short date in front of a note of another day', () => {
    const at = new Date(2026, 11, 4, 23, 55).getTime();
    expect(noteTimeLabel(at, now)).toBe(`4 Dec ${formatTime(at)}`);
  });
});
