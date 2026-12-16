import { describe, expect, it } from 'vitest';
import { hasTrunkFix, trunkFixTitle } from './trunkFix';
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
