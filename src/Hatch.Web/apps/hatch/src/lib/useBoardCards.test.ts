import { describe, expect, it } from 'vitest';
import { wantedKeys } from './useBoardCards';

describe('wantedKeys', () => {
  it('names each key once, in a fixed order, so the same set is the same read', () => {
    expect(wantedKeys(['HA-3', 'HA-1', 'HA-3', 'HA-2'])).toEqual(['HA-1', 'HA-2', 'HA-3']);
    expect(wantedKeys(['HA-2', 'HA-1'])).toEqual(wantedKeys(['HA-1', 'HA-2']));
  });

  it('is empty for none', () => {
    expect(wantedKeys([])).toEqual([]);
  });
});
