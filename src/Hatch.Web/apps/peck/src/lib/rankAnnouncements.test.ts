import { describe, expect, it } from 'vitest';
import { announcementsFor, movedTo, standing } from './rankAnnouncements';
import { LINE_ID } from './rankDrop';

const order = ['A', 'B', 'C', LINE_ID, 'D'];
const titles: Record<string, string> = { A: 'Water the plants', B: 'Take out bins', C: 'Wash up', D: 'Call the plumber' };
const say = announcementsFor(order, (id) => titles[id]);
const event = (id: string, over?: string) => ({ active: { id }, over: over ? { id: over } : null }) as never;

describe('standing', () => {
  it('counts the rows and never the line, and says which side of it', () => {
    expect(standing(order, 'C')).toBe('3 of 4, before the line');
    expect(standing(order, 'D')).toBe('4 of 4, after the line');
  });
});

describe('movedTo', () => {
  it('puts the row where it is over, the line shifting to make room', () => {
    expect(movedTo(order, 'C', 'D')).toEqual(['A', 'B', LINE_ID, 'D', 'C']);
    expect(movedTo(order, 'D', 'A')).toEqual(['D', 'A', 'B', 'C', LINE_ID]);
  });

  it('leaves it where it was over nothing', () => {
    expect(movedTo(order, 'B', undefined)).toEqual(order);
  });
});

describe('announcementsFor', () => {
  it('says where the row stands as it is picked up, moved, dropped and put back', () => {
    expect(say.onDragStart!(event('C'))).toBe('Picked up Wash up, 3 of 4, before the line.');
    expect(say.onDragOver!(event('C', 'C'))).toBeUndefined();
    expect(say.onDragOver!(event('C', 'D'))).toBe('Moved Wash up, 4 of 4, after the line.');
    expect(say.onDragEnd!(event('C', 'A'))).toBe('Dropped Wash up, 1 of 4, before the line.');
    expect(say.onDragCancel!(event('C', 'D'))).toBe('Put back Wash up, 3 of 4, before the line.');
  });
});
