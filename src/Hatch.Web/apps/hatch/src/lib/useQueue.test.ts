import { describe, expect, it, vi } from 'vitest';

/* No DOM test environment exists, so `react` is stubbed just far enough to run
   the hook as a function: state is inert and a callback is itself. See
   useUtilization.test.ts's own comment for the fuller version of this. */
vi.mock('react', () => ({
  useState: (initial: unknown) => [initial, vi.fn()],
  useCallback: (fn: unknown) => fn,
}));

vi.mock('../api/client', () => ({
  getQueue: vi.fn(),
  getProjects: vi.fn(),
}));

import { getProjects, getQueue } from '../api/client';
import { useQueue } from './useQueue';

describe('useQueue', () => {
  it('asks for no descriptions, on load and on choosing a runner', async () => {
    vi.mocked(getQueue).mockResolvedValue([]);
    vi.mocked(getProjects).mockResolvedValue([]);

    const { load, choose } = useQueue();
    await load();
    expect(getQueue).toHaveBeenCalledWith(null, true, false);

    await choose('Nimbus');
    expect(getQueue).toHaveBeenCalledWith('Nimbus', true, false);
  });
});
