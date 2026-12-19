import { beforeEach, describe, expect, it, vi } from 'vitest';
import { clearAreaGoal, setAreaGoal } from '../api/client';
import {
  gapSentence,
  goalCaption,
  goalCounts,
  goalDay,
  goalLevels,
  goalState,
  nextGoalLevel,
  noGoalSentence,
  nothingWrittenSentence,
  writeClearGoal,
  writeSetGoal,
} from './readinessGoal';
import type { ReadinessGoal, ReadinessLevel } from '../types';

vi.mock('../api/client', () => ({ setAreaGoal: vi.fn(), clearAreaGoal: vi.fn() }));

const goal = (over: Partial<ReadinessGoal> = {}): ReadinessGoal => ({
  level: 7,
  levelName: 'Shown in operation',
  by: '2027-06-30',
  met: false,
  pastDate: false,
  nothingWritten: false,
  gap: [],
  ...over,
});

const levels: ReadinessLevel[] = Array.from({ length: 10 }, (_, level) => ({ level, name: `L${level}`, stage: 'Concept', meaning: '', proof: '' }));

describe('goalState', () => {
  it('is met before it is past, and unmet otherwise', () => {
    expect(goalState({ met: true, pastDate: false })).toBe('met');
    expect(goalState({ met: false, pastDate: true })).toBe('past');
    expect(goalState({ met: false, pastDate: false })).toBe('unmet');
  });
});

describe('goalDay', () => {
  it('reads a day in UTC, with the year only when asked', () => {
    expect(goalDay('2027-03-31')).toBe('31 Mar');
    expect(goalDay('2027-06-30', true)).toBe('30 Jun 2027');
    expect(goalDay('2027-01-01')).toBe('1 Jan');
  });

  it('gives back what it cannot read', () => {
    expect(goalDay('soon')).toBe('soon');
  });
});

describe('goalCaption', () => {
  it('names the goal and its day, or the goal alone', () => {
    expect(goalCaption({ by: '2027-03-31' })).toBe('Goal · 31 Mar');
    expect(goalCaption({ by: null })).toBe('Goal');
  });
});

describe('the levels a goal may take', () => {
  it("are those above the area's own, up to 9", () => {
    expect(goalLevels(levels, { level: 5 }).map((l) => l.level)).toEqual([6, 7, 8, 9]);
    expect(goalLevels(levels, { level: 0 }).map((l) => l.level)).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9]);
    expect(goalLevels(levels, { level: 9 })).toEqual([]);
  });

  it('start on the level above, and there is none at 9', () => {
    expect(nextGoalLevel({ level: 5 })).toBe(6);
    expect(nextGoalLevel({ level: 9 })).toBeNull();
  });
});

describe('the sentences', () => {
  it('count the gap, in the singular for one', () => {
    const gap = (n: number) =>
      Array.from({ length: n }, (_, i) => ({ capabilityId: i, shortName: 'x', level: 6, state: 'not_checked' as const, stage: 'not_started' }));

    expect(gapSentence(5, goal({ gap: gap(3) }))).toBe('The gap: 3 capabilities between TRL 5 and 7 that do not hold yet.');
    expect(gapSentence(5, goal({ gap: gap(1) }))).toBe('The gap: 1 capability between TRL 5 and 7 that does not hold yet.');
    expect(gapSentence(5, goal())).toBe('No capability between TRL 5 and 7 is waiting to hold.');
  });

  it('say nothing is written, dropping "or above" at 9', () => {
    expect(nothingWrittenSentence({ level: 7 })).toBe('Nothing is written at TRL 7 or above. A goal cannot be met until something is.');
    expect(nothingWrittenSentence({ level: 9 })).toBe('Nothing is written at TRL 9. A goal cannot be met until something is.');
  });

  it('say where an area with no goal stands', () => {
    expect(noGoalSentence({ name: 'Billing', level: 4 })).toBe('No goal is set. Billing stands at TRL 4.');
  });
});

describe('goalCounts', () => {
  it('counts every set goal, met too, and those past their day', () => {
    const areas = [{ goal: goal() }, { goal: goal({ met: true }) }, { goal: goal({ pastDate: true }) }, { goal: null }, {}];

    expect(goalCounts(areas)).toEqual({ set: 3, past: 1 });
  });
});

describe('the writes', () => {
  beforeEach(() => vi.clearAllMocks());

  it('set a goal, a blank day sent as none, and answer null', async () => {
    vi.mocked(setAreaGoal).mockResolvedValue({} as never);

    expect(await writeSetGoal(4, 7, '2027-06-30')).toBeNull();
    expect(setAreaGoal).toHaveBeenCalledWith(4, { level: 7, by: '2027-06-30' });
    expect(await writeSetGoal(4, 7, '  ')).toBeNull();
    expect(setAreaGoal).toHaveBeenLastCalledWith(4, { level: 7, by: null });
  });

  it("answer the server's own refusal", async () => {
    vi.mocked(setAreaGoal).mockRejectedValue(new Error("A goal must be above the area's level."));

    expect(await writeSetGoal(4, 3, '')).toBe("A goal must be above the area's level.");
  });

  it('clear a goal, or answer the refusal', async () => {
    vi.mocked(clearAreaGoal).mockResolvedValueOnce(undefined);
    expect(await writeClearGoal(4)).toBeNull();
    expect(clearAreaGoal).toHaveBeenCalledWith(4);

    vi.mocked(clearAreaGoal).mockRejectedValueOnce(new Error('Not for a key.'));
    expect(await writeClearGoal(4)).toBe('Not for a key.');
  });
});
