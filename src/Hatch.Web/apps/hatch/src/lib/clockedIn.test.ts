import { beforeEach, describe, expect, it, vi } from 'vitest';

const getRunningWorkSession = vi.fn();
vi.mock('../api/client', () => ({ getRunningWorkSession: () => getRunningWorkSession() }));

import { clockedInWords, readRunning } from './clockedIn';

const START = '2026-12-14T08:00:00.000Z';

describe('readRunning', () => {
  beforeEach(() => getRunningWorkSession.mockReset());

  it('is the start, in milliseconds, for a running session', async () => {
    getRunningWorkSession.mockResolvedValueOnce({ session: { startedAt: START, endedAt: null } });
    expect(await readRunning()).toBe(Date.parse(START));
  });

  it.each([
    ['no session', { session: null }],
    ['an ended session', { session: { startedAt: START, endedAt: '2026-12-14T09:00:00.000Z' } }],
    ['a start that is not a date', { session: { startedAt: 'yesterday-ish', endedAt: null } }],
    ['a start that is not a string', { session: { startedAt: 5, endedAt: null } }],
    ['an answer with no session', {}],
    ['an answer that is not an object', 'ok'],
    ['an empty answer', null],
  ])('is null for %s', async (_name, answer) => {
    getRunningWorkSession.mockResolvedValueOnce(answer);
    expect(await readRunning()).toBeNull();
  });

  it('is null, and throws nothing, when the read is refused or fails', async () => {
    getRunningWorkSession.mockRejectedValueOnce(new Error('403'));
    expect(await readRunning()).toBeNull();
  });
});

describe('clockedInWords', () => {
  const start = Date.parse(START);
  const at = (ms: number) => clockedInWords(start, start + ms);

  it('reads hours and minutes, as Peck writes them', () => {
    expect(at(0)).toBe('0h 0m');
    expect(at(59_000)).toBe('0h 0m');
    expect(at(5 * 60_000)).toBe('0h 5m');
    expect(at((2 * 60 + 5) * 60_000 + 30_000)).toBe('2h 5m');
  });

  it('reads 0h 0m for a start in the future', () => {
    expect(at(-60_000)).toBe('0h 0m');
  });
});
