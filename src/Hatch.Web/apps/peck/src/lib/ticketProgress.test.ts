import { describe, expect, it } from 'vitest';
import type { TodoTicket } from '../keep/types';
import { progressOf } from './ticketProgress';

const ticket = (over: Partial<TodoTicket> = {}): TodoTicket => ({
  key: 'HA-1',
  title: 'A ticket',
  column: 'In Review',
  landed: false,
  waits: false,
  place: 6,
  places: 8,
  ...over,
});

describe('progressOf', () => {
  it('fills the segments up to and including the ticket\'s column, and says where in words', () => {
    expect(progressOf(ticket())).toEqual({ filled: 6, total: 8, shelved: false, words: 'In Review, 6 of 8' });
  });

  it('draws a ticket in the first column with one segment filled', () => {
    expect(progressOf(ticket({ column: 'Backlog', place: 1 }))).toMatchObject({ filled: 1, total: 8, words: 'Backlog, 1 of 8' });
  });

  it('fills every segment for a ticket in a terminal column', () => {
    expect(progressOf(ticket({ column: 'Done', landed: true, place: 8 }))).toEqual({
      filled: 8,
      total: 8,
      shelved: false,
      words: 'Done, 8 of 8',
    });
  });

  it('fills none and says shelved for a ticket in a deferred column', () => {
    expect(progressOf(ticket({ column: 'Parked', landed: true, place: 0 }))).toEqual({
      filled: 0,
      total: 8,
      shelved: true,
      words: 'Parked, shelved',
    });
  });

  it('draws nothing for a ticket the reader may not see', () => {
    expect(progressOf(ticket({ key: '', title: '', column: '', place: 0, places: 0 }))).toBeNull();
  });

  it('draws nothing where the copy has no count of the board\'s columns', () => {
    expect(progressOf(ticket({ place: undefined, places: undefined }))).toBeNull();
    expect(progressOf(ticket({ places: 0 }))).toBeNull();
  });

  it('treats a missing place as the shelf, and a place past the last column as the last', () => {
    expect(progressOf(ticket({ place: undefined }))).toMatchObject({ filled: 0, shelved: true });
    expect(progressOf(ticket({ place: 12 }))).toMatchObject({ filled: 8, total: 8, words: 'In Review, 8 of 8' });
  });

  it('leaves the column out of the words where the ticket has none', () => {
    expect(progressOf(ticket({ column: '' }))?.words).toBe('6 of 8');
  });
});
