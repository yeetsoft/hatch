import { describe, expect, it } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import { settle, type SessionState } from './useWorkSessionPage';

const session: TimeSession = { id: 'ws-1', startedAt: 1, endedAt: 2, purpose: null, notes: [], tickets: [], lines: [], seconds: 0, hours: 0, focus: null };
const ready: SessionState = { kind: 'ready', session };

describe('settle', () => {
  it('shows the session a read brought', () => {
    const fresh = { ...session, purpose: 'New' };

    expect(settle({ kind: 'loading' }, { kind: 'ok', session: fresh })).toEqual({ kind: 'ready', session: fresh });
    expect(settle(ready, { kind: 'ok', session: fresh })).toEqual({ kind: 'ready', session: fresh });
  });

  it('says a session is missing even where one was drawn: it was deleted elsewhere', () => {
    expect(settle(ready, { kind: 'missing' })).toEqual({ kind: 'missing' });
  });

  it.each([
    ['needs-signal', 'no-signal'],
    ['signed-out', 'signed-out'],
    ['failed', 'failed'],
    ['refused', 'failed'],
  ] as const)('says %s as %s where nothing was drawn', (read, shown) => {
    const outcome = read === 'refused' ? ({ kind: 'refused', sentence: 'No.' } as const) : ({ kind: read } as const);

    expect(settle({ kind: 'loading' }, outcome)).toEqual({ kind: shown });
  });

  it('keeps a session drawn through a read that brings none back', () => {
    expect(settle(ready, { kind: 'needs-signal' })).toBe(ready);
    expect(settle(ready, { kind: 'failed' })).toBe(ready);
  });
});
