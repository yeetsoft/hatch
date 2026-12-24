import { describe, expect, it } from 'vitest';
import { feedStandingSentence, screeningStandingSentence, shapingSentence } from './feedSentence';
import type { ProjectFeedStanding, ProjectScreeningStanding } from '../types';

function standing(overrides: Partial<ProjectFeedStanding>): ProjectFeedStanding {
  return {
    projectId: 1,
    projectKey: 'HA',
    floor: 6,
    count: 4,
    kind: 'due',
    sentence: 'HA: 4 ideas waiting against a floor of 6. A brainstorm for 10 ideas is due.',
    openKey: null,
    nextMayFileAt: null,
    ...overrides,
  };
}

function screeningStanding(overrides: Partial<ProjectScreeningStanding>): ProjectScreeningStanding {
  return {
    projectId: 1,
    projectKey: 'HA',
    on: true,
    unread: 12,
    kind: 'open',
    sentence: 'HA: 12 pitches from outside unread. HA-40 is reading 25.',
    openKey: null,
    nextMayFileAt: null,
    ...overrides,
  };
}

describe('feedStandingSentence', () => {
  it('picks the sentence of the project asked for, by id', () => {
    const feeds = [standing({ projectId: 1, sentence: 'one' }), standing({ projectId: 2, projectKey: 'AER', sentence: 'two' })];
    expect(feedStandingSentence(feeds, 2)).toBe('two');
  });

  it('is null where the feed is off', () => {
    const feeds = [standing({ floor: null, kind: 'off', sentence: 'HA: the feed is off.' })];
    expect(feedStandingSentence(feeds, 1)).toBeNull();
  });

  it('is null before the read arrives, and for a project it holds nothing for', () => {
    expect(feedStandingSentence(null, 1)).toBeNull();
    expect(feedStandingSentence([], 1)).toBeNull();
    expect(feedStandingSentence([standing({ projectId: 3 })], 1)).toBeNull();
  });
});

describe('screeningStandingSentence', () => {
  it('picks the sentence of the project asked for, by id', () => {
    const screenings = [screeningStanding({ projectId: 1, sentence: 'one' }), screeningStanding({ projectId: 2, projectKey: 'AER', sentence: 'two' })];
    expect(screeningStandingSentence(screenings, 2)).toBe('two');
  });

  it('is null where nothing is unread', () => {
    const screenings = [screeningStanding({ unread: 0, kind: 'clear', sentence: 'HA: nothing from outside unread.' })];
    expect(screeningStandingSentence(screenings, 1)).toBeNull();
  });

  it('is null before the read arrives, and for a project it holds nothing for', () => {
    expect(screeningStandingSentence(null, 1)).toBeNull();
    expect(screeningStandingSentence([], 1)).toBeNull();
    expect(screeningStandingSentence([screeningStanding({ projectId: 3 })], 1)).toBeNull();
  });
});

describe('shapingSentence', () => {
  it('reads the limit the project holds', () => {
    expect(shapingSentence({ shapingDailyLimit: 12 })).toBe('Files up to 12 shaping tickets a day.');
  });

  it('reads as 5 where the server predates the field', () => {
    expect(shapingSentence({})).toBe('Files up to 5 shaping tickets a day.');
  });

  it('says ticket, not tickets, for one', () => {
    expect(shapingSentence({ shapingDailyLimit: 1 })).toBe('Files up to 1 shaping ticket a day.');
  });
});
