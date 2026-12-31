import { describe, expect, it, vi } from 'vitest';
import { LEAVES_NONE_WARNING, MOVERS, PICK_RULE, ableRunners, arriveAtLine, asideAsk, asideLine, canChoose, chooseLabel, chosenLine, chosenWho, restartAsk, restartLine, driverIntervals, intervalWords, secondsWords, STATE_CHIPS, actClause, approvedHeading, arrivalWords, buildWord, cardFor, checkCell, failedLine, folded, footWords, lampCounts, lampWord, lines, moverChip, openKeyAfterPress, ordinal, priorityLabel, priorityMark, questionMark, readAge, readLine, reviewHeading, gateWords, runnerLine, sinceWords, stateChip, standingWords, timeWords, watchMeter, watchWords } from './trains';
import type { IssueCard, Train, TrainRestart, TrainRunner, TrainWatch } from '../types';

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
  election: {
    runners: [],
    watch: { watching: false, sentence: '', headKey: null, readySince: null, lastPassedOver: null, lastPassedOverAt: null, nextPassOverAt: null, passOvers: 0, boundSeconds: 600 },
    press: { may: true, refusal: null },
  },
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
  'rides', 'boarding', 'needs-approval', 'being-fixed', 'pull-request-waiting', 'blocked', 'parked',
];

describe('state chips', () => {
  it('has a chip with words for all fourteen states', () => {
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

describe('checkCell', () => {
  it('draws a tick, a cross and a dash, each with its words', () => {
    expect(checkCell('passed')).toEqual({ mark: '\u2713', words: 'passed', tone: 'success' });
    expect(checkCell('failed')).toEqual({ mark: '\u2717', words: 'failed', tone: 'danger' });
    expect(checkCell('not-reached')).toEqual({ mark: '\u2013', words: 'not reached', tone: 'muted' });
  });

  it('draws a word it does not know as it came', () => {
    expect(checkCell('skipped')).toEqual({ mark: '?', words: 'skipped', tone: 'muted' });
  });
});

describe('sinceWords', () => {
  // NOW is Wednesday 16 December 2026.
  it('says today, a weekday inside six days, and else the date', () => {
    expect(sinceWords('2026-12-16T00:00:01Z', NOW)).toBe('today');
    expect(sinceWords('2026-12-14T23:00:00Z', NOW)).toBe('Monday');
    expect(sinceWords('2026-12-10T12:00:00Z', NOW)).toBe('Thursday');
    expect(sinceWords('2026-12-09T12:00:00Z', NOW)).toBe('9 Dec');
    expect(sinceWords('2026-01-02T12:00:00Z', NOW)).toBe('2 Jan');
  });

  it('draws a time it cannot read as it came', () => {
    expect(sinceWords('soon', NOW)).toBe('soon');
  });
});

describe('timeWords', () => {
  it('says the time of day in UTC, as the read does', () => {
    expect(timeWords('2026-12-16T12:05:30Z')).toBe('12:05 UTC');
    expect(timeWords('2026-12-16T21:00:00+02:00')).toBe('19:00 UTC');
  });
});

describe('runnerLine', () => {
  const runner = (over: Partial<TrainRunner> = {}): TrainRunner => ({
    name: 'Britta',
    runningSince: '2026-12-14T09:00:00Z',
    lastHeardAt: ago(20),
    checks: [],
    drives: false,
    result: '',
    ...over,
  });

  it('says since when a runner heard from lately has been running', () => {
    expect(runnerLine(runner(), NOW, 90)).toBe('running since Monday');
    expect(runnerLine(runner({ runningSince: '2026-12-16T01:00:00Z' }), NOW, 90)).toBe('running since today');
  });

  it('says when a runner not heard from within the read\'s bound was last heard', () => {
    expect(runnerLine(runner({ lastHeardAt: ago(240) }), NOW, 90)).toBe('heard from 4 minutes ago');
    expect(runnerLine(runner({ lastHeardAt: ago(90) }), NOW, 90)).toBe('running since Monday');
  });

  it('says a runner never heard from has not been', () => {
    expect(runnerLine(runner({ lastHeardAt: null, runningSince: null }), NOW, 90)).toBe('never heard from');
  });
});

describe('watchWords and watchMeter', () => {
  const watch = (over: Partial<TrainWatch> = {}): TrainWatch => ({
    watching: true,
    sentence: "OPS's train has watched OPS-7 since 12:01 UTC.",
    headKey: 'OPS-7',
    readySince: '2026-12-16T12:01:00Z',
    lastPassedOver: null,
    lastPassedOverAt: null,
    nextPassOverAt: '2026-12-16T12:11:00Z',
    passOvers: 0,
    boundSeconds: 600,
    ...over,
  });
  const at = (time: string) => new Date(`2026-12-16T${time}Z`);

  it('says the read\'s sentence and when the driver is passed over', () => {
    expect(watchWords(watch())).toBe("OPS's train has watched OPS-7 since 12:01 UTC. It passes the driver over at 12:11 UTC.");
  });

  it('says again only once the driver has been passed over', () => {
    expect(watchWords(watch({ passOvers: 1 }))).toContain('It passes the driver over again at 12:11 UTC.');
  });

  it('adds nothing where no pass-over is due, and says only the read\'s words where no head is watched', () => {
    expect(watchWords(watch({ nextPassOverAt: null }))).toBe("OPS's train has watched OPS-7 since 12:01 UTC.");
    expect(watchWords(watch({ watching: false, sentence: 'Not watching.' }))).toBe('Not watching.');
  });

  it('measures the wait from the moment of the read, in minutes where the bound is whole minutes', () => {
    expect(watchMeter(watch(), at('12:05:00'))).toEqual({ elapsed: 240, bound: 600, words: '4 of 10 minutes', percent: 40 });
  });

  it('measures in seconds where the bound is not whole minutes', () => {
    const meter = watchMeter(watch({ boundSeconds: 90, nextPassOverAt: '2026-12-16T12:01:30Z' }), at('12:01:00'));
    expect(meter).toMatchObject({ elapsed: 60, bound: 90, words: '60 of 90 seconds' });
  });

  it('holds between zero and the bound', () => {
    expect(watchMeter(watch(), at('11:00:00'))).toMatchObject({ elapsed: 0, words: '0 of 10 minutes' });
    expect(watchMeter(watch(), at('13:00:00'))).toMatchObject({ elapsed: 600, words: '10 of 10 minutes', percent: 100 });
  });

  it('draws no meter where no head is watched or no pass-over is due', () => {
    expect(watchMeter(watch({ watching: false }), at('12:05:00'))).toBeNull();
    expect(watchMeter(watch({ nextPassOverAt: null }), at('12:05:00'))).toBeNull();
  });
});

describe('PICK_RULE', () => {
  it('says who drives, and how the tests are asked', () => {
    expect(PICK_RULE).toBe(
      'Of the runners with every tick, the one running longest drives. The tests are asked left to right and stop at the first that fails.',
    );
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

describe('the presses', () => {
  const runner = (name: string, checks: string[]): TrainRunner => ({ name, runningSince: null, lastHeardAt: null, checks, drives: false, result: '' });
  const P = 'passed';
  const F = 'failed';

  it('lets only a runner with every test passed be chosen: the rule the board re-checks', () => {
    expect(canChoose(runner('a', [P, P, P]))).toBe(true);
    expect(canChoose(runner('a', [P, F, 'not-reached']))).toBe(false);
    expect(canChoose(runner('a', []))).toBe(false);
  });

  it('says who the only one able is, and nothing where there is a choice', () => {
    const one = [runner('Britta', [P, P]), runner('Jeff', [P, F])];
    expect(ableRunners(one).map((r) => r.name)).toEqual(['Britta']);
    expect(chooseLabel(one)).toBe('Britta is the only one able');
    expect(chooseLabel([runner('Britta', [P]), runner('Jeff', [P])])).toBeNull();
    expect(chooseLabel([runner('Jeff', [F])])).toBe('No runner is able');
  });

  it('asks the restart in the words the design gives, and nothing about merging more than "nothing is merged"', () => {
    expect(restartAsk('OPS', 'Britta', 30)).toBe("Restart OPS's train? Britta hears it within 30 seconds. Nothing is merged by this press.");
    expect(restartAsk('OPS', null, 30)).toContain('Nobody can drive it now');
    expect(restartAsk('OPS', 'Britta', 0)).toContain('on its next beat');
    expect(asideAsk('OPS', 'Britta')).toBe('Set Britta aside from OPS? It stops driving OPS until somebody puts it back.');
    expect(LEAVES_NONE_WARNING).toBe('Nobody else can drive this project right now, so its train would stand with no driver.');
  });

  const restart = (over: Partial<TrainRestart> = {}): TrainRestart => ({ sequence: 1, by: 'Dana', at: ago(6), heard: [], driverSilent: false, next: null, ...over });

  it('follows a restart from asked, to heard, to what the driver did next', () => {
    expect(restartLine(restart(), 'Britta', 30, NOW)).toMatchObject({
      state: 'asked',
      words: "Restart asked 6 seconds ago, by Dana. Waiting for Britta's loop to hear it, within 30 seconds.",
    });
    const heard = restart({ heard: [{ runner: 'Britta', at: ago(4) }] });
    expect(restartLine(heard, 'Britta', 30, NOW)).toMatchObject({ state: 'heard', lead: 'Britta restarted its train 4 seconds ago.' });
    const next = restart({ heard: heard.heard, next: { kind: 'act', text: 'Britta merged OPS-7', at: ago(2) } });
    expect(restartLine(next, 'Britta', 30, NOW).words).toContain('Britta merged OPS-7 2 seconds ago.');
  });

  it('does not count another runner hearing it as the driver hearing it', () => {
    const other = restart({ heard: [{ runner: 'Jeff', at: ago(4) }] });
    expect(restartLine(other, 'Britta', 30, NOW).state).toBe('asked');
  });

  it('says a silent driver plainly and stops waiting', () => {
    const line = restartLine(restart({ driverSilent: true }), 'Britta', 30, NOW);
    expect(line.state).toBe('silent');
    expect(line.words).toContain('has not heard it, and the board has stopped waiting');
  });

  it('says who chose a runner, and where it does not drive, why and who drives instead', () => {
    const chosen = { runner: 'Annie', by: 'Dana', at: ago(120), drives: false, failedTest: 'checkout', result: 'Cannot drive. It holds no checkout.', instead: 'Jeff' };
    expect(chosenWho(chosen, NOW)).toBe('Annie was chosen by Dana, 2 minutes ago.');
    expect(chosenLine(chosen)).toBe('Annie is chosen to drive, but does not. Cannot drive. It holds no checkout. Jeff drives instead.');
    expect(chosenLine({ ...chosen, instead: null })).toContain('Nobody drives.');
    expect(chosenLine({ ...chosen, drives: true })).toBeNull();
    expect(chosenLine(null)).toBeNull();
  });

  it('says who set a runner aside, and when', () => {
    expect(asideLine({ runner: 'Troy', by: 'Dana', at: ago(180) }, NOW)).toBe('Set aside by Dana, 3 minutes ago');
  });
});
