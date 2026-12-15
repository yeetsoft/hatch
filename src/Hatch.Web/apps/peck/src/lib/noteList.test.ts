import { describe, expect, it } from 'vitest';
import { deleteSessionQuestion, entriesByTime, mergeNotes, noteTimeLabel } from './noteList';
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

const line = (id: string, at: number, kind: 'todo_made' | 'todo_done' = 'todo_made') => ({ id, kind, at, todo: null });

describe('entriesByTime', () => {
  it('puts notes and lines in one list, oldest first', () => {
    const entries = entriesByTime([note('n1', 10), note('n2', 30)], [line('l1', 20)]);

    expect(entries.map((entry) => (entry.type === 'note' ? entry.note.id : entry.line.id))).toEqual(['n1', 'l1', 'n2']);
    expect(entries.map((entry) => entry.type)).toEqual(['note', 'line', 'note']);
  });

  it('puts the lower id first where a note and a line share a time', () => {
    const ids = (entries: ReturnType<typeof entriesByTime>) => entries.map((entry) => (entry.type === 'note' ? entry.note.id : entry.line.id));

    expect(ids(entriesByTime([note('b', 10)], [line('a', 10)]))).toEqual(['a', 'b']);
    expect(ids(entriesByTime([note('a', 10)], [line('b', 10)]))).toEqual(['a', 'b']);
  });

  it('is empty with neither', () => {
    expect(entriesByTime([], [])).toEqual([]);
  });
});

describe('deleteSessionQuestion', () => {
  const some = (count: number) => Array.from({ length: count }, (_, index) => index);

  it('asks plainly of a session with nothing in it', () => {
    expect(deleteSessionQuestion([], [])).toBe('Delete this session?');
  });

  it('counts notes alone as it always has', () => {
    expect(deleteSessionQuestion(some(1), [])).toBe('Delete this session and its 1 note?');
    expect(deleteSessionQuestion(some(3), [])).toBe('Delete this session and its 3 notes?');
  });

  it('counts lines alone', () => {
    expect(deleteSessionQuestion([], some(1))).toBe('Delete this session and its 1 todo line?');
    expect(deleteSessionQuestion([], some(2))).toBe('Delete this session and its 2 todo lines?');
  });

  it('counts both', () => {
    expect(deleteSessionQuestion(some(2), some(1))).toBe('Delete this session and its 2 notes and 1 todo line?');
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
