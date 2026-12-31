import { beforeEach, describe, expect, it, vi } from 'vitest';

/* No DOM test environment exists, so `react` is stubbed with just enough of a
   runtime to run a hook again and again as a component would: refs that last, and
   effects that run after a render when their dependencies changed, cleaning up
   first. */
const rt = vi.hoisted(() => {
  type Slot = { current?: unknown; deps?: unknown[]; cleanup?: unknown };
  const state = { slots: [] as Slot[], at: 0, queued: [] as (() => void)[], context: null as unknown };
  return state;
});

vi.mock('react', () => ({
  createContext: (value: unknown) => ({ value }),
  useContext: () => rt.context,
  useRef: (initial: unknown) => {
    const slot = (rt.slots[rt.at] ??= { current: initial });
    rt.at += 1;
    return slot;
  },
  useEffect: (effect: () => unknown, deps?: unknown[]) => {
    const slot = (rt.slots[rt.at] ??= {});
    rt.at += 1;
    const same = slot.deps && deps && slot.deps.length === deps.length && slot.deps.every((d, i) => Object.is(d, deps[i]));
    if (same) return;
    rt.queued.push(() => {
      if (typeof slot.cleanup === 'function') slot.cleanup();
      slot.deps = deps;
      slot.cleanup = effect();
    });
  },
}));

import type { Issue, IssueCard, Status } from '../types';
import { DEFAULT_FILTER } from './filter';
import { useConsoleHost, useConsoleMoves, useIssueInView } from './useConsole';
import type { ConsoleHost, ConsoleMoves, HeldMoves } from './useConsole';

/** One render of the page, named as a component is so the hook may be called in it: the hook runs, then the effects it queued. */
function Page(host: ConsoleHost | null) {
  rt.at = 0;
  rt.queued = [];
  useConsoleHost(host);
  rt.queued.forEach((run) => run());
}

const cards = [{ key: 'HA-1' }] as IssueCard[];
const statuses = [{ id: 1 }] as Status[];
const filter = { ...DEFAULT_FILTER, project: 'HA' };
const projects = [] as never[];
const visibleKeys = new Set(['HA-1']);
const created = { key: 'HA-2', type: 'task' } as Issue;

function pageHost(onFiled: ConsoleHost['onFiled']): ConsoleHost {
  return {
    cards,
    statuses,
    visibleKeys,
    paused: false,
    onTake: vi.fn(),
    onFiled,
    closePeek: vi.fn(),
    openQueue: vi.fn(),
    openTrains: vi.fn(),
    filters: { filter, projects, onChange: vi.fn() },
  };
}

describe('useConsoleHost', () => {
  const setHost = vi.fn();

  beforeEach(() => {
    rt.slots = [];
    setHost.mockClear();
    rt.context = { setHost, setMoves: vi.fn(), newIssue: vi.fn() };
  });

  it("offers the board's cards, columns and filter, which are what the one dialog is fed", () => {
    Page(pageHost(vi.fn().mockResolvedValue(undefined)));

    const offered = setHost.mock.calls.at(-1)![0] as ConsoleHost;
    expect(offered.cards).toBe(cards);
    expect(offered.statuses).toBe(statuses);
    expect(offered.filters.filter).toBe(filter);
    expect(offered.filters.projects).toBe(projects);
  });

  it('no longer offers a dialog of its own to open', () => {
    Page(pageHost(vi.fn().mockResolvedValue(undefined)));

    expect(setHost.mock.calls.at(-1)![0]).not.toHaveProperty('onNewIssue');
  });

  it("calls the page's latest after-filing step, and does not offer the host again for it", async () => {
    const first = vi.fn().mockResolvedValue(undefined);
    const second = vi.fn().mockResolvedValue(undefined);
    Page(pageHost(first));
    const offered = setHost.mock.calls.at(-1)![0] as ConsoleHost;
    setHost.mockClear();

    Page(pageHost(second));
    await offered.onFiled(created);

    expect(setHost).not.toHaveBeenCalled();
    expect(first).not.toHaveBeenCalled();
    expect(second).toHaveBeenCalledWith(created);
  });

  it('waits for the page, so the dialog changes page only once the board is reloaded', async () => {
    let finish: () => void = () => {};
    const events: string[] = [];
    Page(pageHost(() => new Promise<void>((resolve) => (finish = resolve)).then(() => void events.push('reloaded'))));
    const offered = setHost.mock.calls.at(-1)![0] as ConsoleHost;

    const filed = offered.onFiled(created).then(() => events.push('navigate'));
    await Promise.resolve();
    expect(events).toEqual([]);

    finish();
    await filed;
    expect(events).toEqual(['reloaded', 'navigate']);
  });

  it("calls the page's latest closePeek, and does not offer the host again for it", () => {
    const first = pageHost(vi.fn().mockResolvedValue(undefined));
    const second = pageHost(vi.fn().mockResolvedValue(undefined));
    Page(first);
    const offered = setHost.mock.calls.at(-1)![0] as ConsoleHost;
    setHost.mockClear();

    Page(second);
    offered.closePeek();

    expect(setHost).not.toHaveBeenCalled();
    expect(first.closePeek).not.toHaveBeenCalled();
    expect(second.closePeek).toHaveBeenCalledTimes(1);
  });

  it('is a step that does nothing once the page has gone', async () => {
    Page(pageHost(vi.fn().mockResolvedValue(undefined)));
    const offered = setHost.mock.calls.at(-1)![0] as ConsoleHost;

    Page(null);

    expect(setHost).toHaveBeenLastCalledWith(null);
    await expect(offered.onFiled(created)).resolves.toBeUndefined();
  });
});

describe('useIssueInView', () => {
  it("is whatever its own context carries - ConsoleProvider's live value", () => {
    rt.context = 'HA-4';
    expect(useIssueInView()).toBe('HA-4');
  });

  it('is null where nothing is in view', () => {
    rt.context = null;
    expect(useIssueInView()).toBeNull();
  });
});

describe('useConsoleMoves', () => {
  const setMoves = vi.fn();
  const projectsByKey = new Map();

  const Moves = (moves: ConsoleMoves) => {
    rt.at = 0;
    rt.queued = [];
    useConsoleMoves(moves);
    rt.queued.forEach((run) => run());
  };
  const page = (over: Partial<ConsoleMoves> = {}): ConsoleMoves => ({
    pageKey: null,
    peekedKey: null,
    projectsByKey,
    send: vi.fn(),
    reload: vi.fn(),
    ...over,
  });
  const held = () => setMoves.mock.calls.at(-1)![0] as HeldMoves;

  beforeEach(() => {
    rt.slots = [];
    setMoves.mockClear();
    rt.context = { setHost: vi.fn(), setMoves, newIssue: vi.fn() };
  });

  it("offers the page's own priority path, and calls the latest of it", async () => {
    const first = vi.fn().mockResolvedValue(undefined);
    const second = vi.fn().mockResolvedValue(undefined);
    Moves(page({ setPriority: first }));
    const offered = held();
    setMoves.mockClear();

    Moves(page({ setPriority: second }));
    await offered.setPriority!('HA-1', 'paused');

    expect(setMoves).not.toHaveBeenCalled();
    expect(first).not.toHaveBeenCalled();
    expect(second).toHaveBeenCalledWith('HA-1', 'paused');
  });

  it('offers none where the page gives none', () => {
    Moves(page());

    expect(held().setPriority).toBeUndefined();
  });
});
