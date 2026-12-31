import { describe, expect, it } from 'vitest';
import { hasTrunkFix, trunkFixBlocked, trunkFixSaid, trunkFixTitle } from './trunkFix';
import type { TrunkFix } from '../types';

const fix = (over: Partial<TrunkFix> = {}): TrunkFix => ({
  canonical: 'github.com/o/r',
  trunk: 'main',
  sha: 'abc',
  since: null,
  checks: ['api', 'CI'],
  ...over,
});

describe('trunkFixTitle', () => {
  it('names the trunk and its failing checks, in the order sent', () => {
    expect(trunkFixTitle([fix()])).toBe('Fixes the trunk - main is failing (api, CI)');
  });

  it('leaves out the parentheses where no check is named', () => {
    expect(trunkFixTitle([fix({ checks: [] })])).toBe('Fixes the trunk - main is failing');
  });

  it('names each repository where more than one trunk is failing', () => {
    expect(trunkFixTitle([fix(), fix({ canonical: 'github.com/o/s', trunk: 'trunk', checks: ['web'] })])).toBe(
      'Fixes the trunk - github.com/o/r main is failing (api, CI); Fixes the trunk - github.com/o/s trunk is failing (web)',
    );
  });

  it('is empty where there is nothing to say', () => {
    expect(trunkFixTitle(null)).toBe('');
  });
});

describe('hasTrunkFix', () => {
  it('reads null, absent and empty as none', () => {
    expect(hasTrunkFix(null)).toBe(false);
    expect(hasTrunkFix(undefined)).toBe(false);
    expect(hasTrunkFix([])).toBe(false);
  });

  it('reads a list with an entry as set', () => {
    expect(hasTrunkFix([fix()])).toBe(true);
  });
});

describe('trunkFixSaid', () => {
  it('names the trunk and its checks', () => {
    expect(trunkFixSaid([fix({ checks: ['build', 'test'] })])).toBe('main: build, test');
  });

  it('leaves out the colon where no check is named', () => {
    expect(trunkFixSaid([fix({ checks: [] })])).toBe('main');
  });

  it('names each repository first where more than one trunk is named', () => {
    expect(trunkFixSaid([fix(), fix({ canonical: 'github.com/o/s', trunk: 'trunk', checks: ['web'] })])).toBe(
      'github.com/o/r main: api, CI; github.com/o/s trunk: web',
    );
  });

  it('is empty where there is nothing to say', () => {
    expect(trunkFixSaid(null)).toBe('');
    expect(trunkFixSaid([])).toBe('');
  });
});

describe('trunkFixBlocked', () => {
  const open = { isTerminal: false, isDeferred: false };
  const issue = (over: Record<string, unknown> = {}) => ({
    key: 'HA-14',
    type: 'task' as const,
    projectKey: 'HA',
    trunkFix: null,
    failingTrunks: [fix()],
    childKeys: [] as string[],
    childBeyondScope: false,
    ...over,
  });

  it('is null for a task in an open column where a trunk is failing', () => {
    expect(trunkFixBlocked(issue(), open)).toBeNull();
  });

  it('refuses an epic and an ambition first', () => {
    expect(trunkFixBlocked(issue({ type: 'epic', failingTrunks: null }), { ...open, isTerminal: true })).toContain('is an epic');
    expect(trunkFixBlocked(issue({ type: 'ambition' }), open)).toContain('is an ambition');
  });

  it('lets a childless work ticket carry the fix, and refuses one with a child', () => {
    expect(trunkFixBlocked(issue({ type: 'work' }), open)).toBeNull();
    const said = 'HA-14 has children, and no session writes code on it';
    expect(trunkFixBlocked(issue({ type: 'work', childKeys: ['HA-15'] }), open)).toBe(said);
    expect(trunkFixBlocked(issue({ type: 'work', childBeyondScope: true }), open)).toBe(said);
    expect(trunkFixBlocked(issue({ type: 'task', childKeys: ['HA-15'] }), open)).toBeNull();
  });

  it('refuses a finished or a deferred column, before the failing trunk', () => {
    expect(trunkFixBlocked(issue({ failingTrunks: null }), { ...open, isTerminal: true })).toContain('finished or deferred');
    expect(trunkFixBlocked(issue(), { ...open, isDeferred: true })).toContain('finished or deferred');
  });

  it('refuses where no trunk is failing, null or empty', () => {
    expect(trunkFixBlocked(issue({ failingTrunks: null }), open)).toBe(
      'No trunk of HA is failing, so there is nothing for HA-14 to fix',
    );
    expect(trunkFixBlocked(issue({ failingTrunks: [] }), open)).toContain('No trunk of HA is failing');
  });

  it('never blocks a ticked box, so a finished issue can be let go', () => {
    const ticked = issue({ type: 'epic', trunkFix: [fix()], failingTrunks: null });
    expect(trunkFixBlocked(ticked, { ...open, isTerminal: true })).toBeNull();
  });
});
