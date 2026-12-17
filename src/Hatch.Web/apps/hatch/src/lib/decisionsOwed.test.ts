import { describe, expect, it } from 'vitest';
import type { DecisionsOwedStep } from '../types';
import { actorWords, barsOf, chartLabel, limitFraction, plotTop, stepWords, waitWords } from './decisionsOwed';

const step = (questions: number, pullRequests: number, oldest: number | null = null): DecisionsOwedStep => ({
  start: '2026-12-15T00:00:00Z',
  end: '2026-12-16T00:00:00Z',
  questions,
  pullRequests,
  oldestWaitSeconds: oldest,
});

describe('waitWords', () => {
  it('reads null as none, never 0', () => {
    expect(waitWords(null)).toBe('none');
  });

  it('reads a zero wait as a wait, not as none', () => {
    expect(waitWords(0)).toBe('under a minute');
  });

  it('says the two largest units', () => {
    expect(waitWords(40 * 60)).toBe('40 minutes');
    expect(waitWords(60)).toBe('1 minute');
    expect(waitWords(5 * 3600 + 10 * 60 + 9)).toBe('5 hours 10 minutes');
    expect(waitWords(3600)).toBe('1 hour');
    expect(waitWords(2 * 86400 + 3 * 3600)).toBe('2 days 3 hours');
    expect(waitWords(86400)).toBe('1 day');
  });
});

describe('actorWords', () => {
  it('names each kind', () => {
    expect(actorWords('person')).toBe('person');
    expect(actorWords('key')).toBe('key');
    expect(actorWords('board')).toBe('board');
    expect(actorWords('unknown')).toBe('unknown');
  });
});

describe('barsOf', () => {
  it('sizes both halves against the tallest stack', () => {
    const [a, b] = barsOf([step(1, 1), step(2, 2)], null);

    expect(a.questionsFraction).toBe(0.25);
    expect(a.pullRequestsFraction).toBe(0.25);
    expect(b.questionsFraction).toBe(0.5);
    expect(b.pullRequestsFraction).toBe(0.5);
  });

  it('sizes against the limit when it is above every stack', () => {
    const [a] = barsOf([step(1, 1)], 8);

    expect(a.questionsFraction).toBe(0.125);
  });

  it('never divides by 0 when everything is zero', () => {
    const [a] = barsOf([step(0, 0)], null);

    expect(a.questionsFraction).toBe(0);
    expect(a.pullRequestsFraction).toBe(0);
  });

  it('carries each step instant and a hover title', () => {
    const [a] = barsOf([step(1, 2, 3600)], null, 'en-GB');

    expect(a.at).toBe('2026-12-16T00:00:00Z');
    expect(a.label).toContain('1 question waiting');
    expect(a.label).toContain('2 pull requests waiting');
    expect(a.label).toContain('oldest waited 1 hour');
  });
});

describe('limitFraction', () => {
  it('is null with no limit', () => {
    expect(limitFraction([step(1, 1)], null)).toBeNull();
  });

  it('is 1 when the limit is the tallest thing', () => {
    expect(limitFraction([step(1, 1)], 5)).toBe(1);
  });

  it('is below 1 when a stack is taller than the limit', () => {
    expect(limitFraction([step(3, 3)], 3)).toBe(0.5);
  });

  it('is 0, not NaN, for a limit of 0 over empty steps', () => {
    expect(limitFraction([step(0, 0)], 0)).toBe(0);
  });
});

describe('plotTop', () => {
  it('is the larger of the tallest stack and the limit', () => {
    expect(plotTop([step(1, 2), step(0, 1)], null)).toBe(3);
    expect(plotTop([step(1, 2)], 7)).toBe(7);
    expect(plotTop([], null)).toBe(0);
  });
});

describe('stepWords', () => {
  it('says nothing waiting when none did', () => {
    expect(stepWords(step(0, 0), 'en-GB')).toContain('nothing waiting');
  });

  it('uses the singular for one', () => {
    expect(stepWords(step(1, 1, 60), 'en-GB')).toContain('1 question waiting, 1 pull request waiting');
  });
});

describe('chartLabel', () => {
  it('names the peak, the oldest wait and the limit', () => {
    const text = chartLabel([step(1, 1, 3600), step(2, 0, 7200)], 4);

    expect(text).toContain('At most 2 waiting');
    expect(text).toContain('oldest waited 2 hours');
    expect(text).toContain('limit is 4');
  });

  it('leaves the limit out when there is none, and says so for no steps', () => {
    expect(chartLabel([step(0, 0)], null)).not.toContain('limit');
    expect(chartLabel([], null)).toContain('no steps');
  });
});
