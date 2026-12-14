import { describe, expect, it } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import { settle, type TimeState } from './useTimeMonth';

const sessions: TimeSession[] = [{ id: 's', startedAt: 1, endedAt: 2, purpose: null, notes: [] }];
const drawn: TimeState = { kind: 'ready', sessions };

describe('settle', () => {
  it('draws what was read', () => {
    expect(settle({ kind: 'loading' }, { kind: 'ok', sessions })).toEqual(drawn);
    expect(settle(drawn, { kind: 'ok', sessions: [] })).toEqual({ kind: 'ready', sessions: [] });
  });

  it('keeps a month drawn through a read that brings none back', () => {
    for (const kind of ['no-signal', 'failed', 'signed-out'] as const) {
      expect(settle(drawn, { kind })).toBe(drawn);
      expect(settle({ kind: 'loading' }, { kind })).toEqual({ kind });
    }
  });
});
