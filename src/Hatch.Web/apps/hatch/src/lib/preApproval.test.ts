import { describe, expect, it } from 'vitest';
import { INHERIT_LEVEL, PRE_APPROVAL_LEVELS, PRE_APPROVAL_OWN_LEVELS, approvalLocked } from './preApproval';
import type { PreApproval } from './preApproval';

const LEVELS: PreApproval[] = ['none', 'express', 'preapproved'];

describe('PRE_APPROVAL_LEVELS', () => {
  it('are in the band order', () => {
    expect(PRE_APPROVAL_LEVELS.map((level) => level.name)).toEqual(LEVELS);
    expect(PRE_APPROVAL_LEVELS.map((level) => level.word)).toEqual(['None', 'Express', 'Pre-approved']);
  });
});

describe('approvalLocked', () => {
  it('never locks the own level', () => {
    for (const level of LEVELS) expect(approvalLocked(level, level, false)).toBe(false);
  });

  it('never locks an approver', () => {
    for (const level of LEVELS) for (const own of LEVELS) expect(approvalLocked(level, own, true)).toBe(false);
  });

  it('locks setting preapproved, and lowering out of it, for a non-approver', () => {
    expect(approvalLocked('preapproved', 'none', false)).toBe(true);
    expect(approvalLocked('preapproved', 'express', false)).toBe(true);
    expect(approvalLocked('none', 'preapproved', false)).toBe(true);
    expect(approvalLocked('express', 'preapproved', false)).toBe(true);
  });

  it('leaves the moves that never touch preapproved open to a non-approver', () => {
    expect(approvalLocked('none', 'express', false)).toBe(false);
    expect(approvalLocked('express', 'none', false)).toBe(false);
  });

  it('never locks a move between Inherit and None', () => {
    expect(approvalLocked('inherit', 'none', false)).toBe(false);
    expect(approvalLocked('none', 'inherit', false)).toBe(false);
  });

  it('locks setting preapproved, and lowering out of it, from Inherit too', () => {
    expect(approvalLocked('inherit', 'preapproved', false)).toBe(true);
    expect(approvalLocked('preapproved', 'inherit', false)).toBe(true);
  });
});

describe('PRE_APPROVAL_OWN_LEVELS', () => {
  it('is Inherit, then the three levels in the band order', () => {
    expect(PRE_APPROVAL_OWN_LEVELS.map((level) => level.name)).toEqual(['inherit', 'none', 'express', 'preapproved']);
    expect(PRE_APPROVAL_OWN_LEVELS[0]).toBe(INHERIT_LEVEL);
  });

  it('is the only list with Inherit: a level in effect is never inherit', () => {
    expect(PRE_APPROVAL_LEVELS.map((level) => level.name)).not.toContain('inherit');
  });
});
