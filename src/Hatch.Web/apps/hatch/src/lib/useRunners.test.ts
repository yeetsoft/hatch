import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/* No DOM test environment exists, so `react` is stubbed just far enough to run
   the hook as a function: state is inert, a callback is itself, and an effect
   runs at once with its cleanup kept. The document is a stand-in whose
   visibility a test sets. */
let cleanups: Array<() => void> = [];
vi.mock('react', () => ({
  useState: (initial: unknown) => [initial, vi.fn()],
  useCallback: (fn: unknown) => fn,
  useEffect: (fn: () => void | (() => void)) => {
    const cleanup = fn();
    if (cleanup) cleanups.push(cleanup);
  },
}));

vi.mock('../api/client', () => ({
  getRunners: vi.fn(),
  getAllRunners: vi.fn(),
  getRunnerByName: vi.fn(),
}));

import { getAllRunners, getRunnerByName, getRunners } from '../api/client';
import { POLL_MS, useRunner, useRunners } from './useRunners';

function stubDocument(state: string) {
  const listeners = new Set<() => void>();
  const doc = {
    visibilityState: state,
    addEventListener: (_t: string, l: () => void) => void listeners.add(l),
    removeEventListener: (_t: string, l: () => void) => void listeners.delete(l),
  };
  vi.stubGlobal('document', doc);
  return {
    set(next: string) {
      doc.visibilityState = next;
      listeners.forEach((l) => l());
    },
  };
}

const HOUR = 60 * 60 * 1000;

describe('useRunners', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    cleanups = [];
    vi.mocked(getRunners).mockReset();
    vi.mocked(getRunners).mockResolvedValue([] as never);
    vi.mocked(getAllRunners).mockReset();
    vi.mocked(getAllRunners).mockResolvedValue([] as never);
  });
  afterEach(() => {
    cleanups.forEach((c) => c());
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('sends nothing while hidden, however long it stays hidden', () => {
    stubDocument('hidden');
    useRunners(true);
    vi.advanceTimersByTime(HOUR);
    expect(getRunners).not.toHaveBeenCalled();
  });

  it('reads once on return, then keeps its interval', () => {
    const d = stubDocument('hidden');
    useRunners(true);
    vi.advanceTimersByTime(HOUR);
    d.set('visible');
    expect(getRunners).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(POLL_MS - 1);
    expect(getRunners).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(1);
    expect(getRunners).toHaveBeenCalledTimes(2);
  });

  it('stops asking when hidden again', () => {
    const d = stubDocument('visible');
    useRunners(true);
    expect(getRunners).toHaveBeenCalledTimes(1);
    d.set('hidden');
    vi.advanceTimersByTime(HOUR);
    expect(getRunners).toHaveBeenCalledTimes(1);
  });

  it('lets an explicit reload ask while hidden', async () => {
    stubDocument('hidden');
    const { reload } = useRunners(true);
    await reload();
    expect(getRunners).toHaveBeenCalledTimes(1);
  });

  it('sends nothing when not enabled, even while visible', () => {
    stubDocument('visible');
    useRunners(false);
    vi.advanceTimersByTime(HOUR);
    expect(getRunners).not.toHaveBeenCalled();
  });

  it('reads the list with ended sessions left out, not the live-only one, when `all` is asked for', () => {
    stubDocument('visible');
    useRunners(true, true);
    expect(getAllRunners).toHaveBeenCalledTimes(1);
    expect(getRunners).not.toHaveBeenCalled();
  });

  it('reads at once when turned on while visible', () => {
    stubDocument('visible');
    useRunners(false);
    expect(getRunners).not.toHaveBeenCalled();
    useRunners(true);
    expect(getRunners).toHaveBeenCalledTimes(1);
  });
});

describe('useRunner', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    cleanups = [];
    vi.mocked(getRunnerByName).mockReset();
    vi.mocked(getRunnerByName).mockResolvedValue({ name: 'Quill' } as never);
  });
  afterEach(() => {
    cleanups.forEach((c) => c());
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('reads the named runner once on mount, and again every interval', () => {
    stubDocument('visible');
    useRunner('Quill');
    expect(getRunnerByName).toHaveBeenCalledTimes(1);
    expect(getRunnerByName).toHaveBeenCalledWith('Quill');
    vi.advanceTimersByTime(POLL_MS - 1);
    expect(getRunnerByName).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(1);
    expect(getRunnerByName).toHaveBeenCalledTimes(2);
  });

  it('reads nothing with no name picked', async () => {
    stubDocument('visible');
    const { reload, runner } = useRunner(undefined);
    vi.advanceTimersByTime(HOUR);
    await reload();
    expect(getRunnerByName).not.toHaveBeenCalled();
    expect(runner).toBeNull();
  });

  it('sends nothing while hidden, however long it stays hidden', () => {
    stubDocument('hidden');
    useRunner('Quill');
    vi.advanceTimersByTime(HOUR);
    expect(getRunnerByName).not.toHaveBeenCalled();
  });

  it('lets an explicit reload ask while hidden', async () => {
    stubDocument('hidden');
    const { reload } = useRunner('Quill');
    await reload();
    expect(getRunnerByName).toHaveBeenCalledTimes(1);
  });
});
