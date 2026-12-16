import { describe, expect, it, vi } from 'vitest';
import { MOVERS, STATE_CHIPS, actClause, approvedHeading, arriveAtLine, arrivalWords, buildWord, failedLine, folded, footWords, lampCounts, lampWord, lines, moverChip, priorityLabel, priorityMark, readAge, readLine, reviewHeading, gateWords, stateChip, standingWords } from './trains';
import type { Train } from '../types';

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

describe('standingWords', () => {
  it('counts the trains that stand, in the singular and the plural', () => {
    expect(standingWords(1)).toBe('1 train is standing');
    expect(standingWords(3)).toBe('3 trains are standing');
  });
});

describe('arriveAtLine', () => {
  const lineOf = (project: string) => ({ dataset: { train: project }, scrollIntoView: vi.fn(), focus: vi.fn() });
  const rootOf = (...lines: ReturnType<typeof lineOf>[]) => ({
    querySelectorAll: () => lines as unknown as NodeListOf<HTMLElement>,
  });

  it('scrolls the line of the project asked for to the top and gives it focus without scrolling again', () => {
    const a = lineOf('AER');
    const b = lineOf('HA');

    expect(arriveAtLine(rootOf(a, b), 'HA')).toBe(true);

    expect(b.scrollIntoView).toHaveBeenCalledWith({ block: 'start' });
    expect(b.focus).toHaveBeenCalledWith({ preventScroll: true });
    expect(a.scrollIntoView).not.toHaveBeenCalled();
    expect(a.focus).not.toHaveBeenCalled();
  });

  it('does nothing for a project that is not drawn as a line, or before there are lines', () => {
    const a = lineOf('AER');

    expect(arriveAtLine(rootOf(a), 'GONE')).toBe(false);
    expect(arriveAtLine(null, 'AER')).toBe(false);
    expect(a.scrollIntoView).not.toHaveBeenCalled();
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
