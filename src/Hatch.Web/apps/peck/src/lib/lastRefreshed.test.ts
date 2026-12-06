import { describe, expect, it } from 'vitest';
import { lastRefreshed } from './lastRefreshed';

const at = (hour: number, minute: number) => ({ answeredAt: Date.UTC(2026, 11, 5, hour, minute) });

describe('lastRefreshed', () => {
  it('is not yet before a first refresh', () => {
    expect(lastRefreshed([])).toBe('Not yet');
  });

  it('is the newest of the lists, as a 24-hour time', () => {
    expect(lastRefreshed([at(9, 14), at(21, 5), at(13, 0)], 'UTC')).toBe('21:05');
  });
});
