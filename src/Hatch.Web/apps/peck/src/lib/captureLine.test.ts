import { describe, expect, it } from 'vitest';
import { CAPTURE_SOURCE, captureOutcome, TITLE_MOST, TOO_LONG } from './captureLine';
import type { Reading } from './readLine';

const reading = (overrides: Partial<Reading> = {}): Reading => ({ title: 'Buy seed', today: false, needsTicket: false, ...overrides });
const outcome = (typed: string, overrides: Partial<Reading> = {}) => captureOutcome(typed, reading(overrides));

describe('captureOutcome', () => {
  it('makes a todo of the title, with the source and nothing it is not told', () => {
    expect(outcome('  Buy seed  ')).toEqual({ kind: 'make', title: 'Buy seed', fields: { title: 'Buy seed', source: CAPTURE_SOURCE }, placeToday: false });
  });

  it.each(['', ' ', '   \t  '])('makes nothing of %j, and says nothing', (typed) => {
    expect(outcome(typed, { title: '' })).toEqual({ kind: 'nothing' });
  });

  it('makes nothing of a line that is marks alone: no title is left', () => {
    expect(outcome('@sam ! #', { title: '', askedBy: { name: 'Sam' }, today: true, needsTicket: true })).toEqual({ kind: 'nothing' });
  });

  it('takes a title of exactly the most', () => {
    const title = 'a'.repeat(TITLE_MOST);
    expect(outcome(title, { title })).toMatchObject({ kind: 'make', title });
  });

  it('refuses a title over the most with a sentence', () => {
    const title = 'a'.repeat(TITLE_MOST + 1);
    expect(outcome(title, { title })).toEqual({ kind: 'refused', sentence: TOO_LONG });
  });

  it('counts the title, not the marks around it', () => {
    const title = 'a'.repeat(TITLE_MOST);
    expect(outcome(`@sam ^fri # ${title}`, { title, askedBy: { name: 'Sam' } }).kind).toBe('make');
  });

  it('carries every field the line sets', () => {
    expect(
      outcome('x', {
        askedBy: { name: 'Dana Smith', personId: 'u-dana' },
        assignee: { personId: 'u-sam', name: 'Sam' },
        dueAt: '2026-12-11',
        needsTicket: true,
        today: true,
      }),
    ).toEqual({
      kind: 'make',
      title: 'Buy seed',
      fields: {
        title: 'Buy seed',
        askedBy: { name: 'Dana Smith', personId: 'u-dana' },
        assignee: { kind: 'person', id: 'u-sam' },
        dueAt: '2026-12-11',
        needsTicket: true,
        source: CAPTURE_SOURCE,
      },
      placeToday: false,
    });
  });

  it('carries an asker typed as a name alone', () => {
    expect(outcome('x', { askedBy: { name: 'jo' } })).toMatchObject({ fields: { askedBy: { name: 'jo' } } });
  });

  it('asks for the todo to be placed in today with `!`', () => {
    expect(outcome('x', { today: true })).toMatchObject({ placeToday: true });
  });

  it('does not place a todo that is someone else’s, though `!` is set', () => {
    expect(outcome('x', { today: true, assignee: { personId: 'u-sam', name: 'Sam' } })).toMatchObject({ placeToday: false });
  });
});

describe('a todo made from the bar', () => {
  it('has the source kind other; meeting mode sets meeting instead', () => {
    expect(CAPTURE_SOURCE).toEqual({ kind: 'other' });
  });
});

describe('captureOutcome in a meeting', () => {
  const source = { kind: 'meeting', name: 'Fernhill weekly' };

  it('says the todo came from the meeting, by kind and name', () => {
    expect(captureOutcome('x', reading(), { source })).toMatchObject({ fields: { source } });
  });

  it('is asked by the chosen person where the line names nobody', () => {
    expect(captureOutcome('x', reading(), { source, askedBy: { name: 'Dana', personId: 'u-dana' } })).toMatchObject({ fields: { askedBy: { name: 'Dana', personId: 'u-dana' } } });
  });

  it('takes an @name in the line over the chosen person, for that line alone', () => {
    const named = reading({ askedBy: { name: 'Theo' } });

    expect(captureOutcome('x', named, { source, askedBy: { name: 'Dana' } })).toMatchObject({ fields: { askedBy: { name: 'Theo' } } });
    expect(captureOutcome('x', reading(), { source, askedBy: { name: 'Dana' } })).toMatchObject({ fields: { askedBy: { name: 'Dana' } } });
  });

  it('has nobody asking where nobody is chosen and the line names nobody', () => {
    const made = captureOutcome('x', reading(), { source });

    expect(made.kind === 'make' && made.fields).not.toHaveProperty('askedBy');
  });

  it('keeps the other source where none is given', () => {
    expect(captureOutcome('x', reading())).toMatchObject({ fields: { source: CAPTURE_SOURCE } });
  });
});
