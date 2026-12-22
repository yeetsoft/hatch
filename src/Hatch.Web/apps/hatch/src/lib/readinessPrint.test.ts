import { describe, expect, it } from 'vitest';
import { areasById, fullName, goalLine, goalMark, goalStateWords, movedLines, workWords } from './readinessPrint';
import type { ReadinessArea } from '../types';

const area = (id: number, name: string, over: Partial<ReadinessArea> = {}): ReadinessArea =>
  ({
    id,
    parentId: null,
    name,
    level: 5,
    levelThen: 5,
    movedAt: null,
    capabilities: [],
    ...over,
  }) as unknown as ReadinessArea;

const NOW = new Date('2026-12-22T12:00:00Z');

describe('fullName', () => {
  const alerts = area(1, 'Alerts');
  const email = area(2, 'Email alerts', { parentId: 1 });
  const byId = areasById([alerts, email]);

  it('names an area under another with the one above it first', () => {
    expect(fullName(email, byId)).toBe('Alerts › Email alerts');
  });

  it('names a top-level area alone', () => {
    expect(fullName(alerts, byId)).toBe('Alerts');
  });

  it('names an area alone where its parent is not to be found', () => {
    expect(fullName(email, new Map())).toBe('Email alerts');
  });
});

describe('goalLine', () => {
  it('says the level, its name and the day with its year', () => {
    expect(goalLine({ level: 8, levelName: 'Complete and qualified', by: '2027-01-15' })).toBe(
      'TRL 8 Complete and qualified by 15 Jan 2027',
    );
  });

  it('leaves the day out of a goal with none', () => {
    expect(goalLine({ level: 8, levelName: 'Complete and qualified', by: null })).toBe('TRL 8 Complete and qualified');
  });
});

describe('goalMark', () => {
  it('is the caption alone while the goal is still to reach', () => {
    expect(goalMark({ by: '2027-01-15', met: false, pastDate: false })).toBe('Goal · 15 Jan');
    expect(goalStateWords({ met: false, pastDate: false })).toBeNull();
  });

  it('says in words that a goal is met or past its date', () => {
    expect(goalMark({ by: '2027-01-15', met: true, pastDate: false })).toBe('Goal · 15 Jan · met');
    expect(goalMark({ by: '2026-12-01', met: false, pastDate: true })).toBe('Goal · 1 Dec · past its date');
  });

  it('says met before past where both are true', () => {
    expect(goalMark({ by: '2026-12-01', met: true, pastDate: true })).toBe('Goal · 1 Dec · met');
  });

  it('reads a goal with no day', () => {
    expect(goalMark({ by: null, met: true, pastDate: false })).toBe('Goal · met');
  });
});

describe('workWords', () => {
  it.each([
    ['planned', 'planned'],
    ['building', 'being built'],
    ['in_review', 'in review'],
    ['not_started', 'not started'],
    ['delivered', 'not started'],
    ['anything else', 'not started'],
  ])('says %s as %s', (stage, words) => {
    expect(workWords(stage)).toBe(words);
  });
});

describe('movedLines', () => {
  const alerts = area(1, 'Alerts', { level: null, levelThen: null });
  const rose = area(2, 'Email Ingest', { level: 6, levelThen: 5, movedAt: '2026-12-20T09:00:00Z' });
  const fell = area(3, 'Billing', { level: 6, levelThen: 7, movedAt: '2026-12-20T09:00:00Z' });
  const under = area(4, 'Email alerts', { parentId: 1, level: 4, levelThen: 3, movedAt: '2026-12-19T09:00:00Z' });
  const still = area(5, 'Search');

  it('has a line for each area that moved, in the order given, and none for one that did not', () => {
    expect(movedLines([alerts, under, rose, fell, still], NOW, 0)).toEqual([
      'Alerts › Email alerts rose from 3 to 4 on 19 Dec',
      'Email Ingest rose from 5 to 6 on 20 Dec',
      'Billing fell from 7 to 6 on 20 Dec',
    ]);
  });

  it('has none where nothing moved', () => {
    expect(movedLines([alerts, still], NOW, 0)).toEqual([]);
  });

  it('names the day in the reader\'s offset', () => {
    expect(movedLines([rose], NOW, 15 * 60)).toEqual(['Email Ingest rose from 5 to 6 on 21 Dec']);
  });
});
