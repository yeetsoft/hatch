import { describe, expect, it, vi } from 'vitest';
import {
  AGENT_ALLOWANCE_HOLDS_NOTHING,
  UNTOUCHED,
  allowanceSentence,
  allowanceStanding,
  climbsSentence,
  climbsStanding,
  keptAfterSave,
  paceChanged,
  projectAgentAllowanceDiff,
  projectClimbsDiff,
  projectShapingDiff,
  savePace,
  savedText,
  shapingSentence,
  shapingStanding,
  type PaceWrites,
} from './readinessPace';
import { HttpError } from './errors';
import type { Project, ReadinessArea, ReadinessClimb, ReadinessProposal } from '../types';

const project = (over: Partial<Project> = {}) => ({ id: 4, ...over }) as Project;

describe('projectClimbsDiff', () => {
  it('writes nothing where the box is untouched or holds what the project does, 3 where it holds none', () => {
    expect(projectClimbsDiff(project(), null)).toBeNull();
    expect(projectClimbsDiff(project(), '3')).toBeNull();
    expect(projectClimbsDiff(project({ areasClimbingAtOnce: 7 }), '7')).toBeNull();
  });

  it('writes a changed number', () => {
    expect(projectClimbsDiff(project(), '5')).toEqual({ atOnce: 5 });
    expect(projectClimbsDiff(project({ areasClimbingAtOnce: 7 }), ' 20 ')).toEqual({ atOnce: 20 });
  });

  it('sends 0 for a blank box or no whole number, for the server to refuse', () => {
    for (const typed of ['', '2.5', 'abc']) expect(projectClimbsDiff(project({ areasClimbingAtOnce: 7 }), typed)).toEqual({ atOnce: 0 });
  });

  it('sends a number out of range as typed', () => {
    expect(projectClimbsDiff(project(), '0')).toEqual({ atOnce: 0 });
    expect(projectClimbsDiff(project(), '101')).toEqual({ atOnce: 101 });
  });
});

describe('projectShapingDiff', () => {
  it('writes nothing where the box is untouched or holds what the project does, 5 where it holds none', () => {
    expect(projectShapingDiff(project(), null)).toBeNull();
    expect(projectShapingDiff(project(), '5')).toBeNull();
    expect(projectShapingDiff(project({ shapingDailyLimit: 12 }), '12')).toBeNull();
  });

  it('writes a changed number', () => {
    expect(projectShapingDiff(project(), '8')).toEqual({ dailyLimit: 8 });
    expect(projectShapingDiff(project({ shapingDailyLimit: 12 }), ' 20 ')).toEqual({ dailyLimit: 20 });
  });

  it('sends 0 for a blank box or no whole number, for the server to refuse', () => {
    for (const typed of ['', '2.5', 'abc']) expect(projectShapingDiff(project({ shapingDailyLimit: 12 }), typed)).toEqual({ dailyLimit: 0 });
  });
});

describe('projectAgentAllowanceDiff', () => {
  const held = (agentAllowancePerDay: number, agentAllowanceHoldsNothing = false) =>
    project({ agentAllowancePerDay, agentAllowanceHoldsNothing });

  it('writes nothing where the box is untouched or holds what the project does', () => {
    expect(projectAgentAllowanceDiff(project(), '0')).toBeNull();
    expect(projectAgentAllowanceDiff(held(7), '7')).toBeNull();
    expect(projectAgentAllowanceDiff(held(7), null)).toBeNull();
  });

  it('writes a changed number, 0 among them', () => {
    expect(projectAgentAllowanceDiff(held(7), ' 20 ')).toEqual({ perDay: 20 });
    expect(projectAgentAllowanceDiff(held(7), '0')).toEqual({ perDay: 0 });
    expect(projectAgentAllowanceDiff(held(7), '101')).toEqual({ perDay: 101 });
  });

  it('sends -1 for a blank box or no whole number, since 0 is a real setting', () => {
    expect(projectAgentAllowanceDiff(held(7), '')).toEqual({ perDay: -1 });
    expect(projectAgentAllowanceDiff(held(0), '')).toEqual({ perDay: -1 });
    expect(projectAgentAllowanceDiff(held(7), '2.5')).toEqual({ perDay: -1 });
  });

  it('leaves a blank box alone where the allowance holds nothing, and sets any number typed', () => {
    expect(projectAgentAllowanceDiff(held(7, true), '')).toBeNull();
    expect(projectAgentAllowanceDiff(held(7, true), '7')).toEqual({ perDay: 7 });
    expect(projectAgentAllowanceDiff(held(0, true), '0')).toEqual({ perDay: 0 });
  });
});

describe('savedText and paceChanged', () => {
  it('opens each box on what is held, or its default', () => {
    expect([savedText(project(), 'climbs'), savedText(project(), 'allowance'), savedText(project(), 'shaping')]).toEqual(['3', '0', '5']);
  });

  it('opens the allowance blank where it holds nothing', () => {
    expect(savedText(project({ agentAllowancePerDay: 8, agentAllowanceHoldsNothing: true }), 'allowance')).toBe('');
  });

  it('knows whether there is anything to save', () => {
    expect(paceChanged(project(), UNTOUCHED)).toBe(false);
    expect(paceChanged(project(), { ...UNTOUCHED, climbs: '3' })).toBe(false);
    expect(paceChanged(project(), { ...UNTOUCHED, shaping: '9' })).toBe(true);
  });
});

describe('savePace', () => {
  const writes = (over: Partial<PaceWrites> = {}): PaceWrites => ({
    climbs: vi.fn(async () => {}),
    allowance: vi.fn(async () => {}),
    shaping: vi.fn(async () => {}),
    ...over,
  });

  it('writes only what changed, to the project given', async () => {
    const sent = writes();
    const result = await savePace(project(), { climbs: '5', allowance: null, shaping: '5' }, sent);
    expect(result).toEqual({ saved: ['climbs'], refused: {} });
    expect(sent.climbs).toHaveBeenCalledWith(4, { atOnce: 5 });
    expect(sent.allowance).not.toHaveBeenCalled();
    expect(sent.shaping).not.toHaveBeenCalled();
  });

  it('tries each by itself, so one refusal leaves the others saved', async () => {
    const sent = writes({
      climbs: vi.fn(async () => {
        throw new HttpError('areas climbing at once is 1 to 100', 400);
      }),
    });
    const result = await savePace(project(), { climbs: '101', allowance: '2', shaping: '9' }, sent);
    expect(result).toEqual({ saved: ['allowance', 'shaping'], refused: { climbs: 'areas climbing at once is 1 to 100' } });
  });

  it('keeps only what was refused typed', () => {
    expect(keptAfterSave({ climbs: '101', allowance: '2', shaping: null }, { climbs: 'no' })).toEqual({
      climbs: '101',
      allowance: null,
      shaping: null,
    });
  });
});

describe('the sentences', () => {
  it('says what climbs do, area for one and areas for more', () => {
    expect(climbsSentence(project())).toBe('Up to 3 areas climb at once. Past that, an area waits in line for a place.');
    expect(climbsSentence(project({ areasClimbingAtOnce: 1 }))).toBe(
      'Up to 1 area climbs at once. Past that, an area waits in line for a place.',
    );
  });

  it('counts the areas climbing, in line and waiting for something else', () => {
    const area = (state: ReadinessClimb['state'], place: number | null = null) =>
      ({ climb: { state, place } }) as ReadinessArea;
    const two = [area('climbing'), area('climbing'), area('climbing'), area('waiting', 1), area('waiting', 2), area('at_rest')];
    const none = { climb: null } as ReadinessArea;

    expect(climbsStanding({ areas: [...two, none] })).toBe('3 climbing now, 2 waiting for a place.');
    expect(climbsStanding({ areas: [...two, area('waiting')] })).toBe(
      '3 climbing now, 2 waiting for a place. 1 more waits for another reason.',
    );
    expect(climbsStanding({ areas: [area('waiting'), area('waiting')] })).toBe(
      '0 climbing now, 0 waiting for a place. 2 more wait for another reason.',
    );
  });

  it('says what the allowance does, at 0, at 1, at more and where it holds nothing', () => {
    expect(allowanceSentence(project())).toBe("Agents only advise: an agent's yes starts no pitch.");
    expect(allowanceSentence(project({ agentAllowancePerDay: 1 }))).toBe(
      "Agents may start up to 1 of this project's own pitches a day. Past that, an agent's yes only advises, and the pitch waits.",
    );
    expect(allowanceSentence(project({ agentAllowancePerDay: 5 }))).toContain('up to 5 of this project');
    expect(allowanceSentence(project({ agentAllowancePerDay: 5, agentAllowanceHoldsNothing: true }))).toBe(AGENT_ALLOWANCE_HOLDS_NOTHING);
  });

  it('counts the pitches started and waiting, those left off the read among them', () => {
    const allowance = { perDay: 5, startedInDay: 2, holdsNothing: false };
    const proposal = {} as ReadinessProposal;
    expect(allowanceStanding({ allowance, proposals: [proposal, proposal], proposalsMore: 1 })).toBe(
      '2 started in the last 24 hours, 3 pitches waiting.',
    );
    expect(allowanceStanding({ allowance, proposals: [proposal] })).toBe('2 started in the last 24 hours, 1 pitch waiting.');
    expect(allowanceStanding({})).toBeNull();
  });

  it('says what the shaping limit does, ticket for one and tickets for more', () => {
    expect(shapingSentence(project())).toBe(
      'Hatch files up to 5 shaping tickets a day. Past that, an ask waits, and is filed oldest first as room opens, on a look every 15 minutes.',
    );
    expect(shapingSentence(project({ shapingDailyLimit: 1 }))).toContain('up to 1 shaping ticket a day.');
  });

  it('counts the shaping tickets filed and the asks waiting', () => {
    const shaping = { dailyLimit: 5, filedInDay: 4, waiting: 2, nextMayFileAt: null };
    expect(shapingStanding({ shaping })).toBe('4 filed in the last 24 hours, 2 asks waiting.');
    expect(shapingStanding({ shaping: { ...shaping, waiting: 1 } })).toBe('4 filed in the last 24 hours, 1 ask waiting.');
    expect(shapingStanding({})).toBeNull();
  });
});
