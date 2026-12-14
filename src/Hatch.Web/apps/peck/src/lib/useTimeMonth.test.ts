import { describe, expect, it } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import { settle, type TimeState } from './useTimeMonth';

const sessions: TimeSession[] = [{ id: 's', startedAt: 1, endedAt: 2, purpose: null, notes: [], tickets: [], lines: [], seconds: 1, hours: 0, focus: null }];
const drawn: TimeState = { kind: 'ready', sessions, rounding: 'none' };

describe('settle', () => {
  it('draws what was read, with the step in force', () => {
    expect(settle({ kind: 'loading' }, { kind: 'ok', sessions, rounding: 'none' })).toEqual(drawn);
    expect(settle(drawn, { kind: 'ok', sessions: [], rounding: 'quarter' })).toEqual({ kind: 'ready', sessions: [], rounding: 'quarter' });
  });

  it('keeps a month drawn through a read that brings none back', () => {
    for (const kind of ['no-signal', 'failed', 'signed-out'] as const) {
      expect(settle(drawn, { kind })).toBe(drawn);
      expect(settle({ kind: 'loading' }, { kind })).toEqual({ kind });
    }
  });
});
