import { describe, expect, it } from 'vitest';
import { feedStandingSentence } from './feedSentence';
import type { ProjectFeedStanding } from '../types';

function standing(overrides: Partial<ProjectFeedStanding>): ProjectFeedStanding {
  return {
    projectId: 1,
    projectKey: 'HA',
    floor: 6,
    count: 4,
    kind: 'due',
    sentence: 'HA: 4 epics waiting against a floor of 6. A brainstorm for 10 ideas is due.',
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
