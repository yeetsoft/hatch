import { describe, expect, it, vi } from 'vitest';
import {
  AWAY_MAX_DAYS,
  awayDate,
  awayInstant,
  awayLine,
  awayMax,
  awayMin,
  endAway,
  memberAwayText,
  saveAway,
  toLocalInput,
} from './awayUntil';
import type { Me } from '../types';

const now = new Date(2026, 11, 24, 10, 30, 45);
const me = (awayUntil: string | null): Me => ({ awayUntil }) as unknown as Me;

describe('the input bounds', () => {
  it('writes local wall time to the minute', () => {
    expect(toLocalInput(new Date(2026, 0, 2, 9, 5))).toBe('2026-01-02T09:05');
  });

  it('starts at now', () => {
    expect(awayMin(now)).toBe('2026-12-24T10:30');
  });

  it('ends a minute inside the sixty days, so the server never refuses the edge', () => {
    expect(AWAY_MAX_DAYS).toBe(60);
    const edge = new Date(now.getTime() + 60 * 86_400_000);
    const max = new Date(awayMax(now)).getTime();
    expect(max).toBeLessThan(edge.getTime());
    expect(edge.getTime() - max).toBeLessThanOrEqual(2 * 60_000);
  });
});

describe('awayInstant', () => {
  it('turns local wall time into an instant', () => {
    expect(awayInstant('2026-12-30T09:00')).toBe(new Date(2026, 11, 30, 9, 0).toISOString());
  });

  it('is null for a blank or unreadable box', () => {
    expect(awayInstant('')).toBeNull();
    expect(awayInstant('  ')).toBeNull();
    expect(awayInstant('soon')).toBeNull();
  });
});

describe('how the date reads', () => {
  it('says 2 January without the year in the same year', () => {
    expect(awayDate(new Date(2026, 11, 30, 9).toISOString(), now)).toBe('30 December');
  });

  it('adds the year when it is not this year', () => {
    expect(awayDate(new Date(2027, 0, 2, 9).toISOString(), now)).toBe('2 January 2027');
  });

  it('reads the card line and the list text', () => {
    const later = new Date(2027, 0, 2, 9).toISOString();
    expect(awayLine(later, now)).toBe('Away until 2 January 2027');
    expect(awayLine(null, now)).toBe('You are here');
    expect(awayLine(new Date(2026, 11, 1).toISOString(), now)).toBe('You are here');
    expect(memberAwayText(later, now)).toBe('away until 2 January 2027');
    expect(memberAwayText(null, now)).toBeNull();
    expect(memberAwayText(undefined, now)).toBeNull();
    expect(memberAwayText(new Date(2026, 11, 1).toISOString(), now)).toBeNull();
  });
});

describe('saveAway and endAway', () => {
  it('sends the instant and announces once answered', async () => {
    const put = vi.fn().mockResolvedValue(me('2026-12-30T09:00:00Z'));
    const announce = vi.fn();
    const result = await saveAway('2026-12-30T09:00', { put, announce });
    expect(put).toHaveBeenCalledWith(new Date(2026, 11, 30, 9, 0).toISOString());
    expect(announce).toHaveBeenCalledTimes(1);
    expect(result).toEqual({ saved: me('2026-12-30T09:00:00Z') });
  });

  it('sends nothing for a blank box', async () => {
    const put = vi.fn();
    const result = await saveAway('', { put, announce: vi.fn() });
    expect(put).not.toHaveBeenCalled();
    expect('error' in result).toBe(true);
  });

  it('gives back the refusal and announces nothing', async () => {
    const put = vi.fn().mockRejectedValue(new Error('That time has passed.'));
    const announce = vi.fn();
    const result = await saveAway('2020-01-01T09:00', { put, announce });
    expect(result).toEqual({ error: 'That time has passed.' });
    expect(announce).not.toHaveBeenCalled();
  });

  it('clears and announces', async () => {
    const clear = vi.fn().mockResolvedValue(me(null));
    const announce = vi.fn();
    expect(await endAway({ clear, announce })).toEqual({ saved: me(null) });
    expect(announce).toHaveBeenCalledTimes(1);
  });
});
