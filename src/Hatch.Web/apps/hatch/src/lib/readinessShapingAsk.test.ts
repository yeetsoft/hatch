import { beforeEach, describe, expect, it, vi } from 'vitest';
import { deleteAreaShape, postAreaShape } from '../api/client';
import type { ReadinessArea, ReadinessCapability, ReadinessGoal, ReadinessProjectShaping, ReadinessShaping } from '../types';
import {
  askability,
  inFlightWords,
  lowerGoalNote,
  outcomeLines,
  previewLine,
  writeAsk,
  writeWithdraw,
} from './readinessShapingAsk';

vi.mock('../api/client', () => ({ postAreaShape: vi.fn(), deleteAreaShape: vi.fn() }));

beforeEach(() => vi.resetAllMocks());

const area = (over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id: 1,
  projectId: 1,
  parentId: null,
  name: 'Alerts',
  summary: null,
  level: 3,
  levelName: null,
  levelStage: null,
  stops: null,
  capabilities: [],
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
  ...over,
});

const goal = (level: number): ReadinessGoal => ({
  level,
  levelName: '',
  by: null,
  met: false,
  pastDate: false,
  nothingWritten: false,
  gap: [],
});

const at = (level: number) => ({ level }) as ReadinessCapability;

const waiting: ReadinessShaping = { state: 'waiting', place: 3, issueKey: null, askedBy: 'ada', askedAt: '' };
const underWay: ReadinessShaping = { state: 'under_way', place: null, issueKey: 'AER-12', askedBy: 'ada', askedAt: '' };

describe('askability', () => {
  it('starts above the higher of the goal and the level', () => {
    expect(askability(area(), 'TRL')).toEqual({ kind: 'askable', from: 3 });
    expect(askability(area({ goal: goal(7) }), 'TRL')).toEqual({ kind: 'askable', from: 7 });
    expect(askability(area({ level: 8, goal: goal(5) }), 'TRL')).toEqual({ kind: 'askable', from: 8 });
  });

  it('refuses a heading, the top of the scale and an ask on its way', () => {
    const why = (over: Partial<ReadinessArea>, label: 'TRL' | 'Level' = 'TRL') => askability(area(over), label);

    expect(why({ level: null })).toEqual({ kind: 'refused', why: 'a heading, no level of its own' });
    expect(why({ level: 9 })).toEqual({ kind: 'refused', why: 'already at TRL 9' });
    expect(why({ level: 9 }, 'Level')).toEqual({ kind: 'refused', why: 'already at Level 9' });
    expect(why({ goal: goal(9) })).toEqual({ kind: 'refused', why: 'already aims at TRL 9' });
    expect(why({ shaping: waiting })).toEqual({ kind: 'refused', why: 'waiting, 3rd in line' });
    expect(why({ shaping: underWay })).toEqual({ kind: 'refused', why: 'AER-12 is shaping it' });
  });
});

describe('inFlightWords', () => {
  it('gives the place of a waiting ask, and the ticket of one under way', () => {
    expect(inFlightWords(waiting)).toEqual({ issueKey: null, words: 'Waiting to be shaped, 3rd in line' });
    expect(inFlightWords(underWay)).toEqual({ issueKey: 'AER-12', words: 'is shaping it' });
  });
});

describe('previewLine', () => {
  const pace = (dailyLimit: number, filedInDay: number, waiting: number): ReadinessProjectShaping => ({
    dailyLimit,
    filedInDay,
    waiting,
    nextMayFileAt: null,
  });

  it('says what is filed now and what waits', () => {
    expect(previewLine(12, pace(5, 0, 0))).toBe('Files 5 shaping tickets now. 7 wait, since this project files 5 a day.');
    expect(previewLine(2, pace(5, 0, 0))).toBe('Files 2 shaping tickets now.');
    expect(previewLine(2, pace(5, 4, 0))).toBe('Files 1 shaping ticket now. 1 waits, since this project files 5 a day.');
  });

  it('gives the day\u2019s room to what already waits', () => {
    expect(previewLine(2, pace(5, 1, 3))).toBe('Files 1 shaping ticket now. 1 waits, since this project files 5 a day.');
    expect(previewLine(2, pace(5, 0, 9))).toBe('Files no shaping ticket now. 2 wait, since this project files 5 a day.');
  });

  it('files none where the day is full, even past a lowered limit', () => {
    expect(previewLine(1, pace(1, 3, 0))).toBe('Files no shaping ticket now. 1 waits, since this project files 1 a day.');
  });

  it('says nothing with nothing ticked, or no pace', () => {
    expect(previewLine(0, pace(5, 0, 0))).toBeNull();
    expect(previewLine(2, null)).toBeNull();
  });
});

describe('lowerGoalNote', () => {
  it('names the first level up to the goal with nothing written', () => {
    const over = { goal: goal(7), capabilities: [at(4), at(5), at(7)] };

    expect(lowerGoalNote(area(over), 'TRL')).toBe(
      'Shaping drafts above the goal. To have TRL 6 drafted, lower the goal first.',
    );
  });

  it('says nothing where every level is written, where there is no goal, and at or under the level', () => {
    expect(lowerGoalNote(area({ goal: goal(5), capabilities: [at(4), at(5)] }), 'TRL')).toBeNull();
    expect(lowerGoalNote(area(), 'TRL')).toBeNull();
    expect(lowerGoalNote(area({ level: 5, goal: goal(5) }), 'TRL')).toBeNull();
  });

  it('says nothing for an area that cannot be asked for', () => {
    expect(lowerGoalNote(area({ goal: goal(7), shaping: waiting }), 'TRL')).toBeNull();
    expect(lowerGoalNote(area({ goal: goal(9) }), 'TRL')).toBeNull();
  });
});

describe('outcomeLines', () => {
  it('groups what was filed, what waits and what was refused', () => {
    const areas = [area(), area({ id: 2, name: 'Billing' }), area({ id: 3, name: 'Search' }), area({ id: 4, name: 'Maps' })];

    expect(
      outcomeLines(
        [
          { areaId: 1, outcome: 'filed', issueKey: 'AER-12' },
          { areaId: 2, outcome: 'waiting', sentence: 'the limit is filed' },
          { areaId: 3, outcome: 'already', sentence: 'Search already has a shaping on its way' },
          { areaId: 4, outcome: 'refused', sentence: 'Maps is a heading' },
        ],
        areas,
      ),
    ).toEqual({
      filed: [{ areaId: 1, name: 'Alerts', issueKey: 'AER-12' }],
      waiting: [{ areaId: 2, name: 'Billing' }],
      waitingWhy: 'the limit is filed',
      refused: [
        { areaId: 3, name: 'Search', why: 'Search already has a shaping on its way' },
        { areaId: 4, name: 'Maps', why: 'Maps is a heading' },
      ],
    });
  });
});

describe('the writes', () => {
  it('answer what the server said', async () => {
    vi.mocked(postAreaShape).mockResolvedValue([{ areaId: 1, outcome: 'filed', issueKey: 'AER-12' }]);

    expect(await writeAsk(7, [1])).toEqual({ outcomes: [{ areaId: 1, outcome: 'filed', issueKey: 'AER-12' }], refusal: null });
    expect(await writeWithdraw(1)).toBeNull();
    expect(postAreaShape).toHaveBeenCalledWith(7, [1]);
    expect(deleteAreaShape).toHaveBeenCalledWith(1);
  });

  it('answer the refusal instead of throwing', async () => {
    vi.mocked(postAreaShape).mockRejectedValue(new Error('AER has no shaping playbook row'));
    vi.mocked(deleteAreaShape).mockRejectedValue(new Error('AER-12 is already filed'));

    expect(await writeAsk(7, [1])).toEqual({ outcomes: null, refusal: 'AER has no shaping playbook row' });
    expect(await writeWithdraw(1)).toBe('AER-12 is already filed');
  });
});
