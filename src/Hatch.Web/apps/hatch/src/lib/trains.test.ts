import { describe, expect, it } from 'vitest';
import { MOVERS, driverIntervals, intervalWords, secondsWords, STATE_CHIPS, actClause, approvedHeading, arrivalWords, buildWord, cardFor, failedLine, folded, footWords, lampCounts, lampWord, lines, moverChip, openKeyAfterPress, ordinal, priorityLabel, priorityMark, questionMark, readAge, readLine, reviewHeading, gateWords, stateChip } from './trains';
import type { IssueCard, Train } from '../types';

const NOW = new Date('2026-12-16T12:00:00Z');
const ago = (seconds: number) => new Date(NOW.getTime() - seconds * 1000).toISOString();

const train = (project: string, over: Partial<Train> = {}): Train => ({
  project,
  lamp: 'waiting',
  next: '',
  landsOnTrunk: false,
  approvedCount: 1,
  trunks: [],
  driver: { name: 'Jeff', lastHeardAt: null, lastAct: null, nextInLine: null, lastWords: null },
  approved: [],
  review: [],
  reviewCount: 0,
  boards: [],
  ...over,
});

describe('readAge', () => {
  it('counts seconds under a minute, where agoPhrase says just now under ten', () => {
    expect(readAge(ago(0), NOW)).toBe('0 seconds ago');
    expect(readAge(ago(1), NOW)).toBe('1 second ago');
    expect(readAge(ago(3), NOW)).toBe('3 seconds ago');
    expect(readAge(ago(59), NOW)).toBe('59 seconds ago');
  });

  it('turns to minutes, hours and days from a minute on', () => {
    expect(readAge(ago(60), NOW)).toBe('1 minute ago');
    expect(readAge(ago(2 * 3600), NOW)).toBe('2 hours ago');
    expect(readAge(ago(3 * 86400), NOW)).toBe('3 days ago');
  });

  it('takes a time in milliseconds, and says never for none', () => {
    expect(readAge(NOW.getTime() - 4000, NOW)).toBe('4 seconds ago');
    expect(readAge(null, NOW)).toBe('never');
  });
});

describe('the read line', () => {
  it('says how old the picture is and how often it reads again', () => {
    expect(readLine(NOW.getTime() - 3000, 5, NOW)).toBe('Read 3 seconds ago. Reads again every 5 seconds while this is open.');
  });

  it('says a failed read failed and how old the kept picture is', () => {
    expect(failedLine(NOW.getTime() - 90_000, NOW)).toBe('The last read failed. This picture is from 1 minute ago.');
  });
});

describe('lampCounts', () => {
  it('counts by lamp in the order standing, waiting, moving, empty, and leaves out a lamp nobody wears', () => {
    const counts = lampCounts([train('A', { lamp: 'empty' }), train('B', { lamp: 'waiting' }), train('C', { lamp: 'standing' }), train('D', { lamp: 'waiting' })]);
    expect(counts.map((c) => c.words)).toEqual(['1 standing', '2 waiting', '1 empty']);
  });
});

describe('lines and folded', () => {
  const trains = [train('A'), train('B', { approvedCount: 0, reviewCount: 0 }), train('C', { approvedCount: 0, reviewCount: 2 }), train('D', { approvedCount: 0, reviewCount: 0 })];

  it('fold projects with neither approved nor in review, keeping the order', () => {
    expect(folded(trains).map((t) => t.project)).toEqual(['B', 'D']);
    expect(lines(trains).map((t) => t.project)).toEqual(['A', 'C']);
  });
});

describe('words', () => {
  it('names the builds', () => {
    expect(buildWord('passes').words).toBe('passing');
    expect(buildWord('fails').words).toBe('failing');
    expect(buildWord('runs').words).toBe('running');
    expect(buildWord('unknown').words).toBe('not known');
    expect(buildWord('anything else').words).toBe('not known');
  });

  it('capitalises a lamp', () => {
    expect(lampWord('standing')).toBe('Standing');
  });

  it('says the last act, or that there was none', () => {
    expect(actClause({ runner: 'J', act: 'merged', issueKey: 'OPS-3', at: ago(7200), elected: true, offElectionSince: null }, NOW)).toBe('last acted 2 hours ago: merged OPS-3');
    expect(actClause(null, NOW)).toBe('has not acted');
  });

  it('says who an arrival was merged by, where it is known', () => {
    expect(arrivalWords({ key: 'X-1', mergedBy: 'Britta', at: ago(120) }, NOW)).toBe('merged by Britta 2 minutes ago');
    expect(arrivalWords({ key: 'X-1', mergedBy: null, at: ago(120) }, NOW)).toBe('arrived 2 minutes ago');
  });

  it('names who no runner can drive in the foot row', () => {
    const name = (k: string) => `Name ${k}`;
    expect(footWords([train('A'), train('B')], name)).toBe('2 projects, each with a driver');
    expect(footWords([train('A', { driver: { name: null, lastHeardAt: null, lastAct: null, nextInLine: null, lastWords: null } })], name)).toBe('No runner can drive Name A');
  });
});

const ALL_STATES = [
  'ready', 'bringing-current', 'waiting-on-checks', 'in-line', 'held-person', 'held-trunk', 'going-back',
  'rides', 'boarding', 'needs-approval', 'being-fixed', 'pull-request-waiting', 'blocked',
];

describe('state chips', () => {
  it('has a chip with words for all thirteen states', () => {
    expect(Object.keys(STATE_CHIPS).sort()).toEqual([...ALL_STATES].sort());
    for (const state of ALL_STATES) expect(stateChip(state).words).not.toBe(state);
  });

  it('draws a state it does not know as it came', () => {
    expect(stateChip('sideways')).toEqual({ words: 'sideways', kind: 'other' });
  });
});

describe('movers', () => {
  it('has a letter for each of the seven', () => {
    expect(Object.values(MOVERS).map((m) => m.letter)).toEqual(['D', 'F', 'R', '#', 'T', 'P', '!']);
  });

  it("takes the read's words, falls back to its own, and draws an unknown kind as it came", () => {
    expect(moverChip({ kind: 'driver', words: 'Jeff' })).toEqual({ letter: 'D', words: 'Jeff' });
    expect(moverChip({ kind: 'turn', words: '' })).toEqual({ letter: '#', words: 'its turn' });
    expect(moverChip({ kind: 'wizard', words: 'a wizard' })).toEqual({ letter: 'W', words: 'a wizard' });
  });
});

describe('priority and headings', () => {
  it('marks each priority as the queue does, and none for normal', () => {
    expect(['emergency', 'expedited', 'normal', 'low', 'economy', 'paused'].map(priorityMark)).toEqual(['!!', '!', null, '-', '~', 'paused']);
    expect(priorityLabel('expedited')).toBe('Expedited');
  });

  it('counts the tickets, and says why a landing project has no train', () => {
    expect(approvedHeading(1)).toBe('1 ticket');
    expect(approvedHeading(3)).toBe('3 tickets, in the order they merge');
    expect(reviewHeading(2, false)).toBe('2 tickets in review');
    expect(reviewHeading(1, true)).toContain('this project lands on its trunk, so it has no pull request, no approved column and no train');
  });

  it('says how a ticket boards, or that nothing is set', () => {
    expect(gateWords(['person'])).toContain('an owner or approver moves it');
    expect(gateWords(['person', 'check'])).toContain("the project's passing check approves it");
    expect(gateWords(['pre-approved'])).toContain('pre-approved');
    expect(gateWords([])).toContain('No way of boarding');
  });
});

describe('the numbers a rule says', () => {
  const driven = (seconds: number | null | undefined, name: string | null = 'Jeff') =>
    train('X', { driver: { name, lastHeardAt: null, lastAct: null, nextInLine: null, lastWords: null, mergeIntervalSeconds: seconds } });

  it('says seconds under a minute and whole minutes from a minute up', () => {
    expect(secondsWords(1)).toBe('1 second');
    expect(secondsWords(90)).toBe('90 seconds');
    expect(secondsWords(59)).toBe('59 seconds');
    expect(secondsWords(60)).toBe('1 minute');
    expect(secondsWords(600)).toBe('10 minutes');
    expect(secondsWords(77)).toBe('77 seconds');
  });

  it('finds the shortest and longest wait the named drivers said', () => {
    expect(driverIntervals([driven(30), driven(5), driven(null), driven(undefined)])).toEqual({ min: 5, max: 30 });
    expect(driverIntervals([driven(5, null)])).toBeNull();
    expect(driverIntervals([])).toBeNull();
  });

  it('says how often the drivers look, or nothing', () => {
    expect(intervalWords([driven(5)])).toBe('every 5 seconds');
    expect(intervalWords([driven(5), driven(5)])).toBe('every 5 seconds');
    expect(intervalWords([driven(5), driven(30)])).toBe('every 5 to 30 seconds');
    expect(intervalWords([driven(30), driven(120)])).toBe('every 30 seconds to 2 minutes');
    expect(intervalWords([driven(null)])).toBeNull();
  });
});

describe('ordinal', () => {
  it('names the usual endings', () => {
    expect([1, 2, 3, 4, 5].map(ordinal)).toEqual(['1st', '2nd', '3rd', '4th', '5th']);
  });

  it('keeps the teens at th, even where the digit would say otherwise', () => {
    expect([11, 12, 13].map(ordinal)).toEqual(['11th', '12th', '13th']);
  });

  it('resumes the usual endings past the teens', () => {
    expect([21, 22, 23, 24, 101, 111, 112, 113, 121].map(ordinal)).toEqual([
      '21st', '22nd', '23rd', '24th', '101st', '111th', '112th', '113th', '121st',
    ]);
  });
});

describe('questionMark', () => {
  it('marks an answered question, a decided one, and one not reached', () => {
    expect(questionMark('answered')).toEqual({ mark: '✓', words: 'Answered' });
    expect(questionMark('decided')).toEqual({ mark: '●', words: 'Where it stands' });
    expect(questionMark('not-reached')).toEqual({ mark: '', words: 'Not reached' });
  });

  it('draws an unknown status as it came', () => {
    expect(questionMark('withdrawn')).toEqual({ mark: 'withdrawn', words: 'withdrawn' });
  });
});

describe('openKeyAfterPress', () => {
  it('opens a key that was closed', () => {
    expect(openKeyAfterPress(null, 'AER-1')).toBe('AER-1');
  });

  it('closes a key that was already open', () => {
    expect(openKeyAfterPress('AER-1', 'AER-1')).toBe(null);
  });

  it('opens the pressed key, closing whatever else was open - across projects', () => {
    expect(openKeyAfterPress('AER-1', 'OPS-9')).toBe('OPS-9');
  });
});

describe('cardFor', () => {
  const card = (key: string): IssueCard => ({
    key,
    projectKey: key.split('-')[0],
    type: 'task',
    title: `Title of ${key}`,
    statusId: 1,
    rank: 0,
    parentKey: null,
    readyAt: null,
    dueAt: null,
    openQuestions: 0,
    assignee: null,
  }) as IssueCard;

  it('finds the board\'s card for a row by key', () => {
    const cards = [card('AER-1'), card('OPS-9')];
    expect(cardFor('OPS-9', cards)).toBe(cards[1]);
  });

  it('is undefined where the board holds no card for it', () => {
    expect(cardFor('AER-1', [card('OPS-9')])).toBeUndefined();
  });
});
