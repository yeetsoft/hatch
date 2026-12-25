import { beforeEach, describe, expect, it, vi } from 'vitest';
import { readFileSync } from 'node:fs';
import { clearAreaGoal, setAreaGoal, slotAreaGoal } from '../api/client';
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
  writeSlotGoal,
  boardSentence,
  climbLine,
  NOTHING_TO_SLOT,
  slotFilesSentence,
  slotPlan,
} from './readinessGoal';
import type { ReadinessArea, ReadinessClimb, ReadinessGap, ReadinessGoal, ReadinessLevel } from '../types';

vi.mock('../api/client', () => ({ setAreaGoal: vi.fn(), clearAreaGoal: vi.fn(), slotAreaGoal: vi.fn() }));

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

  it('put the gap on the board, or answer the refusal', async () => {
    vi.mocked(slotAreaGoal).mockResolvedValueOnce({ key: 'AER-1', title: 'T', carriedIds: [1] });
    expect(await writeSlotGoal(4)).toBeNull();
    expect(slotAreaGoal).toHaveBeenCalledWith(4);

    vi.mocked(slotAreaGoal).mockRejectedValueOnce(new Error('Nothing in the gap is left to put on the board.'));
    expect(await writeSlotGoal(4)).toBe('Nothing in the gap is left to put on the board.');
  });
});

const gapRow = (capabilityId: number, covered: boolean | undefined): ReadinessGap => ({
  capabilityId,
  shortName: `Capability ${capabilityId}`,
  level: 5,
  state: 'not_checked',
  stage: 'not_started',
  ...(covered === undefined ? {} : { covered }),
});

describe('putting a gap on the board', () => {
  const area = (over: Partial<ReadinessGoal> = {}) => ({ name: 'Billing', goal: goal({ level: 6, gap: [gapRow(1, false), gapRow(2, true), gapRow(3, false)], ...over }) });

  it('splits the gap into what it carries and what stays, in gap order', () => {
    const plan = slotPlan(area());

    expect(plan.carries.map((g) => g.capabilityId)).toEqual([1, 3]);
    expect(plan.staying.map((g) => g.capabilityId)).toEqual([2]);
    expect(plan.title).toBe('Billing to TRL 6');
    expect(plan.dueText).toBe('30 Jun 2027');
  });

  it('carries nothing from a read that does not say what is covered', () => {
    const plan = slotPlan(area({ gap: [gapRow(1, undefined)] }));

    expect(plan.carries).toEqual([]);
    expect(plan.staying).toHaveLength(1);
  });

  it('has no day where the goal has none, and nothing where there is no goal', () => {
    expect(slotPlan(area({ by: null })).dueText).toBeNull();
    expect(slotPlan({ name: 'Billing', goal: null })).toEqual({ title: 'Billing', dueText: null, carries: [], staying: [] });
  });

  it('says what it files, with the board and the day where there are some', () => {
    const plan = slotPlan(area());

    expect(slotFilesSentence(plan, 'AER')).toBe("One ambition, Billing to TRL 6, in the AER board's first column, due 30 Jun 2027.");
    expect(slotFilesSentence(plan)).toBe("One ambition, Billing to TRL 6, in the project's first column, due 30 Jun 2027.");
    expect(slotFilesSentence({ ...plan, dueText: null }, 'AER')).toBe("One ambition, Billing to TRL 6, in the AER board's first column.");
  });

  it('says there is nothing to put, and where a goal is on the board', () => {
    expect(NOTHING_TO_SLOT).toBe('Everything in the gap has work behind it, so there is nothing more to put on the board.');
    expect(boardSentence({ key: 'AER-160' })).toBe('On the board as AER-160');
  });
});

// The words the chat message says too: ReadinessMessageTests reads the same file.
describe('the goal words shared with the chat message', () => {
  interface WordsCase {
    name: string;
    areas: ReadinessArea[];
    sentences: Record<string, string | null>;
    stateWords: Record<string, string | null>;
    gapSentences: Record<string, string>;
    nothingWritten: Record<string, string>;
    moved: string[];
  }

  const words = JSON.parse(readFileSync(new URL('./readinessWords.fixture.json', import.meta.url), 'utf8')) as {
    now: string;
    offsetMinutes: number;
    since: string;
    cases: (WordsCase & { since?: string })[];
  };

  for (const c of words.cases) {
    describe(c.name, () => {
      const goals = c.areas.filter((a) => a.goal);

      it('says the gap where it holds nothing, and what is unwritten', () => {
        for (const a of goals) {
          const g = a.goal!;
          if (g.gap.length > 0 || g.met) continue;

          if (g.nothingWritten) expect(nothingWrittenSentence(g)).toBe(c.nothingWritten[a.id]);
          else expect(gapSentence(a.level!, g)).toBe(c.gapSentences[a.id]);
        }
      });

      it('says the gap where it holds capabilities', () => {
        for (const a of goals.filter((x) => x.goal!.gap.length > 0)) expect(gapSentence(a.level!, a.goal!)).toBe(c.gapSentences[a.id]);
      });

      it('names every sentence the fixture holds, and no other', () => {
        const said = goals.filter((a) => a.goal!.gap.length > 0 || (!a.goal!.met && !a.goal!.nothingWritten)).map((a) => String(a.id));

        expect(Object.keys(c.gapSentences).sort()).toEqual(said.sort());
        expect(Object.keys(c.nothingWritten).sort()).toEqual(goals.filter((a) => a.goal!.nothingWritten).map((a) => String(a.id)).sort());
      });
    });
  }
});

describe('the goal\'s sentences for a project with a ladder', () => {
  it('say Level where they say TRL', () => {
    expect(gapSentence(5, { level: 7, gap: [] }, 'Level')).toBe('No capability between Level 5 and 7 is waiting to hold.');
    expect(gapSentence(5, { level: 7, gap: [gapRow(1, true)] }, 'Level')).toBe('The gap: 1 capability between Level 5 and 7 that does not hold yet.');
    expect(nothingWrittenSentence({ level: 7 }, 'Level')).toBe('Nothing is written at Level 7 or above. A goal cannot be met until something is.');
    expect(noGoalSentence({ name: 'Billing', level: 4 }, 'Level')).toBe('No goal is set. Billing stands at Level 4.');
  });

  it('say TRL with no label, as they always did', () => {
    expect(noGoalSentence({ name: 'Billing', level: 4 })).toBe('No goal is set. Billing stands at TRL 4.');
  });

  it('keep the title the server files, which says TRL', () => {
    expect(slotPlan({ name: 'Billing', goal: { level: 6, gap: [] } } as unknown as ReadinessArea).title).toBe('Billing to TRL 6');
  });
});

describe('climbLine', () => {
  const climb = (over: Partial<ReadinessClimb>): ReadinessArea['climb'] => ({
    state: 'climbing',
    open: true,
    level: null,
    issueKey: null,
    workKeys: null,
    place: null,
    reason: null,
    leftOpen: null,
    ...over,
  });
  const said = (over: Partial<ReadinessClimb>) => climbLine({ climb: climb(over) }, 'Level');

  it('names the level and its ticket', () => {
    expect(said({ level: 3, issueKey: 'AER-9' })).toEqual({ lead: 'Climbing to Level 3 with', keys: ['AER-9'] });
  });

  it('names the work already on the board where none is filed', () => {
    expect(said({ level: 3, workKeys: ['AER-4', 'AER-7'] })).toEqual({
      lead: 'Climbing to Level 3 with work already on the board:',
      keys: ['AER-4', 'AER-7'],
    });
  });

  it('says a level with nothing behind it is not filed yet', () => {
    expect(said({ level: 3 })).toEqual({ lead: 'Climbing to Level 3: not filed yet.', keys: [] });
    expect(climbLine({ climb: climb({ level: 3 }) })?.lead).toBe('Climbing to TRL 3: not filed yet.');
  });

  it('gives a waiting climb its place in line, or why it waits', () => {
    expect(said({ state: 'waiting', place: 2 })).toEqual({ lead: 'Waiting for a place, 2nd in line.', keys: [] });
    expect(said({ state: 'waiting', reason: 'Level 3 needs shaping first: write a capability there.' })).toEqual({
      lead: 'Waiting. Level 3 needs shaping first: write a capability there.',
      keys: [],
    });
  });

  it('names what the last climb left open', () => {
    expect(said({ state: 'at_rest', open: false, leftOpen: ['AER-3', 'AER-5'] })).toEqual({
      lead: 'Not climbing. Still open from the last climb:',
      keys: ['AER-3', 'AER-5'],
    });
  });

  it('says nothing for a climb at rest with nothing left open, or with no climb to read', () => {
    expect(said({ state: 'at_rest', open: false })).toBeNull();
    expect(said({ state: 'at_rest' })).toBeNull();
    expect(climbLine({})).toBeNull();
  });
});
